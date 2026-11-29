using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Toolkit.Uwp.Notifications;
using Microsoft.UI.Xaml;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App;

public partial class App : Application
{
    private static Mutex? _singleInstance;
    private static bool _ownsMutex;
    private const string ShowEventName = @"Local\TimeQuest.Show";
    private MainWindow? _window;

    public static IServiceProvider Services { get; private set; } = null!;
    public static MainWindow Window => ((App)Current)._window!;

    public App()
    {
        Log.Info($"Starting TimeQuest {typeof(App).Assembly.GetName().Version} from {AppContext.BaseDirectory}");
        UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var toastActivated = ToastNotificationManagerCompat.WasCurrentProcessToastActivated();
        _singleInstance = new Mutex(true, @"Local\TimeQuest.SingleInstance", out _ownsMutex);
        if (!_ownsMutex && !toastActivated)
        {
            Log.Info("Another instance is running; asking it to show its window");
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show)) show.Set();
            Exit();
            return;
        }

        Services = BuildServices();
        var launchArgs = Environment.GetCommandLineArgs();
        _window = new MainWindow(startHidden: toastActivated || launchArgs.Contains(StartupRegistration.TrayArg));
        _window.Start();
        ListenForShowRequests();
    }

    /// <summary>A second launch signals this event so the running instance comes to the front.</summary>
    private void ListenForShowRequests()
    {
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var dispatcher = _window!.DispatcherQueue;
        new Thread(() =>
        {
            while (show.WaitOne()) dispatcher.TryEnqueue(() => _window.ShowWindow());
        }) { IsBackground = true, Name = "TimeQuest.ShowListener" }.Start();
    }

    private static IServiceProvider BuildServices()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = true,
        });
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddJsonFile(AppPaths.LocalConfigFile, optional: true)
            .AddJsonFile(AppPaths.UserConfigFile, optional: true)
            .AddEnvironmentVariables("TIMEQUEST_");

        var s = builder.Services;
        s.AddSingleton(AppConfig.From(builder.Configuration));
        s.AddSingleton(LocalSettings.Load());
        // Edge Functions set their own per-request timeout (20 s, or longer for AI generation).
        s.AddSingleton(new HttpClient { Timeout = EdgeFunctions.AiTimeout + TimeSpan.FromSeconds(10) });
        s.AddSingleton<LocalCache>(_ => new LocalCache());
        s.AddSingleton<DpapiSessionStore>();
        s.AddSingleton<SupabaseProvider>();
        s.AddSingleton<EdgeFunctions>();
        s.AddSingleton<IAuthService, AuthService>();
        s.AddSingleton<IProfileService, ProfileService>();
        s.AddSingleton<IScheduleService, ScheduleService>();
        s.AddSingleton<IQuestService, QuestService>();
        s.AddSingleton<ITeamService, TeamService>();
        s.AddSingleton<ITemplateService, TemplateService>();
        s.AddSingleton<IAiScheduleService, AiScheduleService>();
        s.AddSingleton<ITrackingService, TrackingService>();
        s.AddSingleton<ISocialService, SocialService>();
        s.AddSingleton<IAnalytics, PostHogAnalytics>();
        s.AddSingleton<ReminderService>();
        s.AddSingleton<RealtimeSync>();
        s.AddSingleton<Navigator>();
        s.AddSingleton<AppState>();
        s.AddTransient<AuthViewModel>();
        s.AddTransient<OnboardingViewModel>();
        s.AddTransient<WeekViewModel>();
        s.AddTransient<QuestDetailViewModel>();
        s.AddTransient<ProfileViewModel>();
        s.AddTransient<TeamViewModel>();
        s.AddTransient<LockerViewModel>();
        s.AddTransient<TemplatesViewModel>();
        s.AddTransient<ProposalViewModel>();
        s.AddTransient<ReviewViewModel>();
        return builder.Build().Services;
    }

    /// <summary>Lets a restarted copy start before this process exits.</summary>
    public static void ReleaseSingleInstance()
    {
        if (_ownsMutex) _singleInstance?.ReleaseMutex();
        _ownsMutex = false;
        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    public static T Get<T>() where T : notnull => Services.GetRequiredService<T>();
}
