using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using H.NotifyIcon;
using Microsoft.Toolkit.Uwp.Notifications;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using TimeQuest.App.Services;
using TimeQuest.App.Themes;
using TimeQuest.App.ViewModels;
using TimeQuest.App.Views;

namespace TimeQuest.App;

public sealed partial class MainWindow : Window
{
    private readonly bool _startHidden;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskbarIcon? _tray;
    private DispatcherQueueTimer? _reminderTimer;
    private bool _quitting;
    private bool _shown;
    private bool _reconnecting;
    private bool _active = true;
    private int _ticks;

    public MainWindow(bool startHidden)
    {
        _startHidden = startHidden;
        InitializeComponent();
        LunaTheme.Attach(RootGrid, App.Get<LocalSettings>().DarkMode);
        SetInitialSize();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "TimeQuest.ico"));
        SetUpTitleBar();
        AppWindow.Closing += OnClosing;

        var nav = App.Get<Navigator>();
        nav.Root = RootFrame;
        App.Get<AppState>().AttachDispatcher(DispatcherQueue);
        App.Get<ReminderService>().ReminderDue += (_, r) => ShellPage.Current?.ShowReminder(r);
        ToastNotificationManagerCompat.OnActivated += e => DispatcherQueue.TryEnqueue(() => _ = HandleToastAsync(e.Argument));
        WeakReferenceMessenger.Default.Register<MainWindow, AnnouncementPostedMessage>(this, (w, m) =>
        {
            if (!m.Mine) w.DispatcherQueue.TryEnqueue(() => ShellPage.Current?.ShowMessage($"{m.AuthorName} posted to your team", m.Body, InfoBarSeverity.Informational));
        });
    }

    public void Start()
    {
        if (!_startHidden) ShowWindow();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            CreateTray();
            var auth = App.Get<IAuthService>();
            var state = await auth.InitializeAsync();
            Log.Info($"Startup auth state: {state}, offline={auth.IsOffline}");
            switch (state)
            {
                case StartupAuthState.NotConfigured:
                    App.Get<Navigator>().ToRoot(typeof(SetupPage));
                    break;
                case StartupAuthState.SignedOut:
                    App.Get<Navigator>().ToRoot(typeof(AuthPage));
                    break;
                default:
                    await EnterAppAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            App.Get<Navigator>().ToRoot(typeof(SetupPage), ex.Message);
        }
        finally
        {
            StartupRing.IsActive = false;
            StartupRing.Visibility = Visibility.Collapsed;
            _ready.TrySetResult();
        }
    }

    /// <summary>After sign-in: load state, start realtime + reminders, then onboarding or the week view.</summary>
    public async Task EnterAppAsync()
    {
        var state = App.Get<AppState>();
        var settings = App.Get<LocalSettings>();
        try
        {
            await state.LoadAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Loading profile failed", ex);
            App.Get<Navigator>().ToRoot(typeof(AuthPage), "Couldn't load your profile. Check your connection and sign in again.");
            return;
        }

        App.Get<IAnalytics>().Identify(state.Profile!.Id, state.Profile.Role);
        await App.Get<RealtimeSync>().StartAsync();
        StartReminderTimer();

        if (!settings.OnboardedUsers.Contains(state.Profile.Id.ToString()))
            App.Get<Navigator>().ToRoot(typeof(OnboardingPage));
        else
            App.Get<Navigator>().ToRoot(typeof(ShellPage));
    }

    public async Task SignOutAsync()
    {
        _reminderTimer?.Stop();
        App.Get<RealtimeSync>().Stop();
        App.Get<ReminderService>().ClearToasts();
        await App.Get<IAuthService>().SignOutAsync();
        App.Get<Navigator>().ToRoot(typeof(AuthPage));
    }

    private void StartReminderTimer()
    {
        var reminders = App.Get<ReminderService>();
        reminders.Tick(DateTimeOffset.UtcNow);
        if (_reminderTimer is null)
        {
            _reminderTimer = DispatcherQueue.CreateTimer();
            _reminderTimer.Interval = TimeSpan.FromSeconds(20);
            _reminderTimer.IsRepeating = true;
            _reminderTimer.Tick += async (_, _) =>
            {
                reminders.Tick(DateTimeOffset.UtcNow);
                if (++_ticks % 3 == 0) await TryReconnectAsync();
            };
        }
        _reminderTimer.Start();
    }

    /// <summary>While offline, retry the stored session about once a minute and resync when it works.</summary>
    private async Task TryReconnectAsync()
    {
        var auth = App.Get<IAuthService>();
        if (!auth.IsOffline || _reconnecting) return;
        _reconnecting = true;
        try
        {
            if (!await auth.TryReconnectAsync()) return;
            Log.Info("Back online");
            var state = App.Get<AppState>();
            await state.LoadAsync();
            await App.Get<RealtimeSync>().StartAsync();
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
        }
        catch (Exception ex)
        {
            Log.Error("Reconnect failed", ex);
        }
        finally
        {
            _reconnecting = false;
        }
    }

    private async Task HandleToastAsync(string argument)
    {
        await _ready.Task;
        var args = ToastArguments.Parse(argument);
        if (!args.TryGetValue("action", out var actionText) || !Enum.TryParse<ReminderAction>(actionText, out var action)) action = ReminderAction.Open;
        args.TryGetValue("rid", out var rid);
        Guid? questId = args.TryGetValue("qid", out var q) && Guid.TryParse(q, out var g) ? g : null;
        Log.Info($"Toast activated: {action} {rid}");

        var reminders = App.Get<ReminderService>();
        var reminder = rid is null ? null : reminders.Find(rid);
        await PerformReminderActionAsync(action, reminder, questId);

        // Launched only to handle a background button (Snooze/Done): don't leave a hidden process behind
        // unless the user keeps the app in the tray.
        if (!_shown && action is ReminderAction.Snooze or ReminderAction.Ack && !App.Get<LocalSettings>().CloseToTray) Quit();
    }

    /// <summary>Shared by toast buttons and the in-app banner / missed list.</summary>
    public async Task PerformReminderActionAsync(ReminderAction action, PlannedReminder? reminder, Guid? questId)
    {
        var reminders = App.Get<ReminderService>();
        questId ??= reminder?.QuestId;
        switch (action)
        {
            case ReminderAction.Snooze when reminder is not null:
                reminders.Snooze(reminder, DateTimeOffset.UtcNow);
                break;
            case ReminderAction.Ack when questId is { } qid:
                if (reminder is not null) reminders.MarkHandled(reminder.Id);
                try
                {
                    var res = await App.Get<IQuestService>().AckBreakAsync(qid);
                    App.Get<AppState>().ApplyStats(res.Stats);
                    App.Get<IAnalytics>().Capture(AnalyticsEvents.BreakAcked, new Dictionary<string, object?> { ["quest_id"] = qid, ["xp"] = res.XpTotalAwarded });
                    ShellPage.Current?.ShowMessage("Break logged", $"+{res.XpTotalAwarded} XP for taking care of yourself.", InfoBarSeverity.Success);
                }
                catch (Exception ex)
                {
                    Log.Error("ack-break failed", ex);
                    ShellPage.Current?.ShowMessage("Couldn't log the break", ex.Message, InfoBarSeverity.Warning);
                }
                break;
            case ReminderAction.Dismiss:
                if (reminder is not null) reminders.MarkHandled(reminder.Id);
                break;
            default:
                if (reminder is not null) reminders.MarkHandled(reminder.Id);
                ShowWindow();
                if (ShellPage.Current is not null && questId is { } id)
                    App.Get<Navigator>().To(typeof(QuestDetailPage), new QuestDetailArgs(id, StartNow: action == ReminderAction.Start));
                break;
        }
        ShellPage.Current?.RefreshMissed();
    }

    public void ShowWindow()
    {
        _shown = true;
        AppWindow.Show();
        Activate();
    }

    public void Quit()
    {
        _quitting = true;
        _tray?.Dispose();
        App.Get<RealtimeSync>().Stop();
        Close();
        Application.Current.Exit();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_quitting || !App.Get<LocalSettings>().CloseToTray || _tray is null) return;
        args.Cancel = true;
        AppWindow.Hide();
        _shown = false;
    }

    /// <summary>XP-style chrome: our own title bar and caption buttons replace the system ones; the left area stays draggable.</summary>
    private void SetUpTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragArea);
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(true, false);
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidPresenterChange || e.DidSizeChange) UpdateMaximizeGlyph();
        };
        Activated += (_, e) =>
        {
            _active = e.WindowActivationState != WindowActivationState.Deactivated;
            ApplyChrome();
            // A window left open (or in the tray) overnight still gets the day's sleep prompt on the next open.
            if (_active && ShellPage.Current is { } shell) _ = shell.CheckPromptsAsync();
        };
        LunaTheme.Changed += (_, _) => ApplyChrome();
    }

    /// <summary>Title bar and frame colors for the current theme and activation state.</summary>
    private void ApplyChrome()
    {
        TitleBar.Background = LunaTheme.Brush(_active ? "LunaTitleBarBrush" : "LunaTitleBarInactiveBrush");
        WindowFrame.BorderBrush = LunaTheme.Brush(_active ? "LunaWindowFrameBrush" : "LunaWindowFrameInactiveBrush");
        CaptionButtons.Opacity = _active ? 1 : 0.7;
        TitleText.Opacity = _active ? 1 : 0.85;
    }

    private void UpdateMaximizeGlyph()
    {
        var maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        MaximizeGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        var label = maximized ? "Restore" : "Maximize";
        ToolTipService.SetToolTip(MaximizeButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(MaximizeButton, label);
        // Keep the blue frame off-screen edges when maximized.
        WindowFrame.BorderThickness = maximized ? new Thickness(0) : new Thickness(3, 0, 3, 3);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => (AppWindow.Presenter as OverlappedPresenter)?.Minimize();

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        if (p.State == OverlappedPresenterState.Maximized) p.Restore();
        else p.Maximize();
    }

    /// <summary>Posts WM_CLOSE so the close goes through AppWindow.Closing (close-to-tray) exactly like the system button.</summary>
    private void Close_Click(object sender, RoutedEventArgs e) =>
        PostMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), 0x0010, IntPtr.Zero, IntPtr.Zero);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    // Startup size in DIPs (same units as XAML). Scaled to the monitor's DPI, capped to the work area, then centered.
    private const int StartWidth = 1600;
    private const int StartHeight = 1000;

    private void SetInitialSize()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var w = Math.Min((int)(StartWidth * scale), (int)(work.Width * 0.95));
        var h = Math.Min((int)(StartHeight * scale), (int)(work.Height * 0.95));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
    }

    private void CreateTray()
    {
        try
        {
            var menu = new MenuFlyout();
            menu.Items.Add(new MenuFlyoutItem { Text = "Open TimeQuest", Command = new RelayCommand(ShowWindow) });
            menu.Items.Add(new MenuFlyoutItem { Text = "Quit", Command = new RelayCommand(Quit) });
            _tray = new TaskbarIcon
            {
                ToolTipText = "TimeQuest",
                IconSource = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "TimeQuest.ico"))),
                ContextFlyout = menu,
                ContextMenuMode = ContextMenuMode.PopupMenu,
                LeftClickCommand = new RelayCommand(ShowWindow),
                NoLeftClickDelay = true,
            };
            _tray.ForceCreate();
        }
        catch (Exception ex)
        {
            Log.Error("Creating tray icon failed", ex);
            _tray = null;
        }
    }
}
