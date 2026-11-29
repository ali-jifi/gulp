using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Dispatching;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

/// <summary>
/// Session-wide state shown in the shell header (XP bar, streak) and shared by pages. Also coordinates
/// reloading quests + rescheduling reminders after local edits and (debounced) Realtime events.
/// </summary>
public sealed partial class AppState : ObservableObject, IRecipient<ScheduleChangedMessage>
{
    private readonly IProfileService _profiles;
    private readonly IQuestService _quests;
    private readonly ITeamService _teams;
    private readonly ReminderService _reminders;
    private readonly SupabaseProvider _supabase;
    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _debounce;

    public AppState(IProfileService profiles, IQuestService quests, ITeamService teams, ReminderService reminders, SupabaseProvider supabase)
    {
        _profiles = profiles;
        _quests = quests;
        _teams = teams;
        _reminders = reminders;
        _supabase = supabase;
        WeakReferenceMessenger.Default.Register(this);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MyCard))]
    public partial Profile? Profile { get; set; }

    [ObservableProperty] public partial TeamInfo? Team { get; set; }

    /// <summary>The user's card from my-stats / cosmetics (equipped items, season tier, team role); null on older servers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MyCard), nameof(TeamRole))]
    public partial PlayerCard? ServerCard { get; set; }
    [ObservableProperty] public partial bool IsOffline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Level), nameof(LevelText), nameof(XpText), nameof(LevelProgressPercent), nameof(StreakText), nameof(MyCard))]
    public partial Stats Stats { get; set; } = Stats.Empty;

    /// <summary>Raised after quests were reloaded (local change or Realtime), so open pages can refresh.</summary>
    public event EventHandler? QuestsChanged;

    public bool IsCoach => Profile?.Role == UserRole.Coach;
    public LevelProgress Progress => Leveling.Progress(Stats.TotalXp);
    public int Level => Progress.Level;
    public string LevelText => $"Lv {Progress.Level}";
    public string XpText => $"{Stats.TotalXp - Progress.LevelStartXp} / {Progress.XpSpanOfLevel} XP";
    public double LevelProgressPercent => Progress.Progress * 100;
    public string StreakText => Stats.StreakDays == 1 ? "1 day" : $"{Stats.StreakDays} days";
    public TeamRole? TeamRole => ServerCard?.Role ?? (Team?.IsCoach == true ? Core.Models.TeamRole.Owner : null);

    /// <summary>Card for the task pane and profile: local name/avatar/level over the server's equipped items.</summary>
    public PlayerCard? MyCard => Profile is not { } p ? null
        : (ServerCard ?? new PlayerCard(p.Id, p.DisplayName, p.AvatarBase, Level)) with { DisplayName = p.DisplayName, AvatarBase = p.AvatarBase, Level = Level };
    public TimeZoneInfo TimeZone => Profile is null ? TimeZoneInfo.Local : SafeZone(Profile.TimeZone);

    public void AttachDispatcher(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

    public async Task LoadAsync()
    {
        Profile = await _profiles.GetProfileAsync();
        OnPropertyChanged(nameof(IsCoach));
        Stats = await _profiles.GetStatsAsync();
        ServerCard = _profiles.CachedCard();
        Team = await _teams.GetMyTeamAsync();
        IsOffline = _supabase.IsOffline;
        _reminders.Load(Profile.Id);
        await RefreshRemindersAsync();
    }

    public async Task RefreshStatsAsync()
    {
        Stats = await _profiles.GetStatsAsync();
        ServerCard = _profiles.CachedCard();
        IsOffline = _supabase.IsOffline;
    }

    public void ApplyStats(Stats stats) => Stats = stats;

    public void SetProfile(Profile profile)
    {
        Profile = profile;
        OnPropertyChanged(nameof(IsCoach));
    }

    /// <summary>Fetches quests from 6h ago through 48h ahead and rebuilds the toast schedule.</summary>
    public async Task RefreshRemindersAsync()
    {
        if (Profile is null) return;
        var now = DateTimeOffset.UtcNow;
        try
        {
            var quests = await _quests.GetQuestsAsync(now.AddHours(-6), now.Add(ReminderPlanner.DefaultHorizon).AddHours(1));
            _reminders.Reschedule(quests, Profile, now);
        }
        catch (Exception ex)
        {
            Log.Error("Refreshing reminders failed", ex);
        }
        IsOffline = _supabase.IsOffline;
    }

    public void Receive(ScheduleChangedMessage message)
    {
        if (_dispatcher is null) return;
        _dispatcher.TryEnqueue(() =>
        {
            // Realtime sends one event per regenerated row; coalesce bursts.
            _debounce ??= CreateDebounce();
            _debounce.Stop();
            _debounce.Interval = TimeSpan.FromMilliseconds(message.Remote ? 1500 : 200);
            _debounce.Start();
        });
    }

    private DispatcherQueueTimer CreateDebounce()
    {
        var t = _dispatcher!.CreateTimer();
        t.IsRepeating = false;
        t.Tick += async (_, _) =>
        {
            await RefreshRemindersAsync();
            QuestsChanged?.Invoke(this, EventArgs.Empty);
        };
        return t;
    }

    public static TimeZoneInfo SafeZone(string id)
    {
        try { return TimeZones.Find(id); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }
}
