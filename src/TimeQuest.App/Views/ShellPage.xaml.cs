using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.Views;

public sealed partial class ShellPage : Page
{
    private readonly Navigator _nav = App.Get<Navigator>();
    private readonly ReminderService _reminders = App.Get<ReminderService>();
    private PlannedReminder? _banner;

    public static ShellPage? Current { get; private set; }
    public AppState State { get; } = App.Get<AppState>();

    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["Week"] = typeof(WeekPage),
        ["Review"] = typeof(ReviewPage),
        ["Team"] = typeof(TeamPage),
        ["Templates"] = typeof(TemplatesPage),
        ["Locker"] = typeof(LockerPage),
        ["Profile"] = typeof(ProfilePage),
    };

    private const double PaneWidth = 176;
    private const double NarrowWidth = 900;
    private bool _narrow;
    private bool _paneOpenWhileNarrow;
    private readonly LocalSettings _settings = App.Get<LocalSettings>();
    private bool _checkingPrompts;
    private DateOnly _sleepDate;
    private DateOnly _checkinWeek;

    public ShellPage()
    {
        InitializeComponent();
        _nav.Content = ContentFrame;
        _nav.ContentNavigated += (_, page) => SyncSelection(page);
        Current = this;
        SizeChanged += Shell_SizeChanged;
        ApplyPane();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ShellRoute route) _nav.To(route.Page, route.Parameter);
        else _nav.To(e.Parameter as Type ?? typeof(WeekPage));
        RefreshMissed();
        await CheckPromptsAsync();
    }

    private void PaneToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_narrow) _paneOpenWhileNarrow = !_paneOpenWhileNarrow;
        else
        {
            _settings.TaskPaneCollapsed = !_settings.TaskPaneCollapsed;
            _settings.Save();
        }
        ApplyPane();
    }

    /// <summary>Narrow windows hide the pane automatically (without changing the saved choice) so pages get the width.</summary>
    private void Shell_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < NarrowWidth;
        if (narrow == _narrow) return;
        _narrow = narrow;
        _paneOpenWhileNarrow = false;
        ApplyPane();
    }

    private void ApplyPane()
    {
        var collapsed = _narrow ? !_paneOpenWhileNarrow : _settings.TaskPaneCollapsed;
        PaneColumn.Width = new GridLength(collapsed ? 0 : PaneWidth);
        TaskPane.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(PaneToggle, collapsed ? "Show the task pane" : "Hide the task pane");
    }

    /// <summary>
    /// First open of a local day: sleep log prompt; first open of a week: check-in about the week that ended. Each is shown at
    /// most once (remembered per user on this device) and skipped when already logged, offline, or without a schedule.
    /// </summary>
    public async Task CheckPromptsAsync()
    {
        if (_checkingPrompts || State.Profile is not { } profile || State.IsOffline) return;
        var today = TimeZones.LocalDate(DateTimeOffset.UtcNow, State.TimeZone);
        var sleepKey = $"{profile.Id}:sleep";
        var checkinKey = $"{profile.Id}:checkin";
        var wantSleep = PromptSchedule.ShouldPromptSleep(today, LastPrompt(sleepKey));
        var wantCheckin = PromptSchedule.ShouldPromptCheckin(today, LastPrompt(checkinKey));
        if (!wantSleep && !wantCheckin) return;

        _checkingPrompts = true;
        try
        {
            if ((await App.Get<IScheduleService>().GetBlocksAsync()).Count == 0 || State.IsOffline) return;
            var tracking = App.Get<ITrackingService>();
            if (wantSleep)
            {
                MarkPrompted(sleepKey, today);
                if (await tracking.GetSleepLogAsync(today) is null)
                {
                    _sleepDate = today;
                    Open(SleepBar);
                }
            }
            if (wantCheckin)
            {
                MarkPrompted(checkinKey, today);
                var week = PromptSchedule.CheckinWeekFor(today);
                var range = WeekMath.WeekOf(week, State.TimeZone);
                // Only ask about a week the user actually had quests in.
                var hadQuests = (await App.Get<IQuestService>().GetQuestsAsync(range.Start, range.End)).Count > 0;
                if (hadQuests && await tracking.GetCheckinAsync(week) is null)
                {
                    _checkinWeek = week;
                    Open(CheckinBar);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Checking daily prompts failed", ex);
        }
        finally
        {
            _checkingPrompts = false;
        }
    }

    private static void Open(InfoBar bar)
    {
        bar.Visibility = Visibility.Visible;
        bar.IsOpen = true;
    }

    // Closed prompt bars are collapsed so they don't add StackPanel spacing above the page.
    private void PromptBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Visibility = Visibility.Collapsed;

    private DateOnly? LastPrompt(string key) => _settings.LastPrompts.TryGetValue(key, out var d) ? d : null;

    private void MarkPrompted(string key, DateOnly date)
    {
        _settings.LastPrompts[key] = date;
        _settings.Save();
    }

    private async void LogSleep_Click(object sender, RoutedEventArgs e)
    {
        SleepBar.IsOpen = false;
        SleepBar.Visibility = Visibility.Collapsed;
        if (await TrackingDialogs.SleepAsync(this, _sleepDate)) ShowMessage("Sleep logged", "Thanks! You can edit it on the Review page.", InfoBarSeverity.Success);
    }

    private async void Checkin_Click(object sender, RoutedEventArgs e)
    {
        CheckinBar.IsOpen = false;
        CheckinBar.Visibility = Visibility.Collapsed;
        if (await TrackingDialogs.CheckinAsync(this, _checkinWeek)) ShowMessage("Check-in saved", "It's part of your weekly review now.", InfoBarSeverity.Success);
    }

    public void ShowReminder(PlannedReminder r)
    {
        _banner = r;
        ReminderBar.Title = r.Reminder.Title;
        ReminderBar.Message = r.Reminder.Body;
        ReminderPrimary.Content = r.IsBreak ? "Done" : "Start";
        ReminderBar.IsOpen = true;
        RefreshMissed();
    }

    public void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        MessageBar.Title = title;
        MessageBar.Message = message;
        MessageBar.Severity = severity;
        MessageBar.IsOpen = true;
    }

    public void RefreshMissed()
    {
        var missed = _reminders.Missed(DateTimeOffset.UtcNow).Where(m => m.Id != _banner?.Id || !ReminderBar.IsOpen).ToList();
        MissedList.ItemsSource = missed;
        MissedCount.Text = missed.Count.ToString();
        NoMissedText.Visibility = missed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ReminderPrimary_Click(object sender, RoutedEventArgs e)
    {
        ReminderBar.IsOpen = false;
        if (_banner is null) return;
        await App.Window.PerformReminderActionAsync(_banner.IsBreak ? ReminderAction.Ack : ReminderAction.Start, _banner, null);
    }

    private async void ReminderSnooze_Click(object sender, RoutedEventArgs e)
    {
        ReminderBar.IsOpen = false;
        if (_banner is null) return;
        await App.Window.PerformReminderActionAsync(ReminderAction.Snooze, _banner, null);
    }

    private async void MissedOpen_Click(object sender, RoutedEventArgs e)
    {
        var r = (PlannedReminder)((FrameworkElement)sender).Tag;
        MissedButton.Flyout.Hide();
        if (r.IsBreak) await App.Window.PerformReminderActionAsync(ReminderAction.Ack, r, null);
        else await App.Window.PerformReminderActionAsync(ReminderAction.Open, r, null);
    }

    private async void MissedDismiss_Click(object sender, RoutedEventArgs e) =>
        await App.Window.PerformReminderActionAsync(ReminderAction.Dismiss, (PlannedReminder)((FrameworkElement)sender).Tag, null);

    private void NavLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Pages.TryGetValue(tag, out var page)) _nav.To(page);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _nav.GoBack();

    /// <summary>Bolds the task-pane link of the current page (pages without a link keep the previous one).</summary>
    private void SyncSelection(Type page)
    {
        var tag = Pages.FirstOrDefault(p => p.Value == page).Key;
        if (tag is null) return;
        foreach (var link in new[] { WeekLink, ReviewLink, TeamLink, TemplatesLink, LockerLink, ProfileLink })
            link.FontWeight = (string)link.Tag == tag ? FontWeights.Bold : FontWeights.Normal;
    }
}
