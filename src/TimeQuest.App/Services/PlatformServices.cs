using System.Net.Http.Json;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Win32;
using Supabase.Realtime.PostgresChanges;
using TimeQuest.App.Data;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;
using static Supabase.Realtime.PostgresChanges.PostgresChangesOptions;

namespace TimeQuest.App.Services;

/// <summary>Sent when blocks or quests may have changed (local edit or Realtime event). Remote = from Realtime.</summary>
public sealed record ScheduleChangedMessage(bool Remote);

public static class AnalyticsEvents
{
    public const string Signup = "signup";
    public const string WeekPopulated = "week_populated";
    public const string QuestCompleted = "quest_completed";
    public const string QuestSkipped = "quest_skipped";
    public const string BreakFired = "break_fired";
    public const string BreakAcked = "break_acked";
    public const string TemplateAssigned = "template_assigned";
    public const string TeamGridOpened = "team_grid_opened";
    public const string QuestionnaireCompleted = "questionnaire_completed";
    public const string ScheduleGenerated = "schedule_generated";
    public const string ProposalAccepted = "proposal_accepted";
    public const string ProposalRejected = "proposal_rejected";
    public const string QuestRated = "quest_rated";
    public const string SleepLogged = "sleep_logged";
    public const string CheckinSubmitted = "checkin_submitted";
    public const string ReviewOpened = "review_opened";
}

/// <summary>PostHog HTTP capture API; a no-op without an API key. Fire-and-forget, never throws.</summary>
public sealed class PostHogAnalytics(AppConfig config, LocalSettings settings, HttpClient http) : IAnalytics
{
    private string _distinctId = settings.InstallId;
    private readonly Dictionary<string, object?> _person = [];

    public void Identify(Guid userId, UserRole role)
    {
        _distinctId = userId.ToString();
        _person["role"] = DbEnum.ToDb(role);
    }

    public void Capture(string eventName, IReadOnlyDictionary<string, object?>? properties = null)
    {
        if (string.IsNullOrWhiteSpace(config.PostHogApiKey)) return;
        var props = new Dictionary<string, object?>(_person) { ["$lib"] = "timequest-windows" };
        if (properties is not null) foreach (var (k, v) in properties) props[k] = v;
        var payload = new { api_key = config.PostHogApiKey, @event = eventName, distinct_id = _distinctId, properties = props, timestamp = DateTimeOffset.UtcNow };
        _ = Task.Run(async () =>
        {
            try { (await http.PostAsJsonAsync($"{config.PostHogHost}/capture/", payload)).Dispose(); }
            catch (Exception ex) { Log.Info($"PostHog capture failed: {ex.Message}"); }
        });
    }
}

/// <summary>Launch at sign-in via the HKCU Run key (unpackaged). The MSIX build declares a StartupTask instead.</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TimeQuest";
    public const string TrayArg = "--tray";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, $"\"{AppPaths.ExePath}\" {TrayArg}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error("Updating startup registration failed", ex);
        }
    }
}

/// <summary>Sent for an announcement posted to the user's team (Realtime insert). Mine = posted by this user.</summary>
public sealed record AnnouncementPostedMessage(Guid TeamId, string AuthorName, string Body, bool Mine);

/// <summary>
/// Subscribes to the user's schedule_blocks and quest_instances changes (supabase/README.md "Realtime"), and to
/// announcements of the user's team (toast + in-app banner for posts by others).
/// </summary>
public sealed class RealtimeSync(SupabaseProvider supabase, AppState state, ISocialService social, LocalSettings settings)
{
    private readonly List<Supabase.Realtime.RealtimeChannel> _channels = [];
    private Supabase.Realtime.RealtimeChannel? _teamChannel;
    private Guid? _teamId;

    public async Task StartAsync()
    {
        if (supabase.IsOffline || supabase.Session is null || _channels.Count > 0) return;
        var uid = supabase.RequireUser();
        try
        {
            supabase.Client.Realtime.SetAuth(supabase.Session.AccessToken!);
            await supabase.Client.Realtime.ConnectAsync();
            await Subscribe($"schedule:{uid}", "schedule_blocks", uid);
            await Subscribe($"quests:{uid}", "quest_instances", uid);
            Log.Info("Realtime subscribed");
        }
        catch (Exception ex)
        {
            Log.Error("Realtime subscribe failed", ex);
        }
        await SyncTeamAsync(state.Team?.Id);
    }

    /// <summary>Follows the user's team: call after joining, creating or leaving one.</summary>
    public async Task SyncTeamAsync(Guid? teamId)
    {
        if (teamId == _teamId && (_teamChannel is not null || teamId is null)) return;
        try
        {
            _teamChannel?.Unsubscribe();
            _teamChannel = null;
            _teamId = teamId;
            if (teamId is not { } id || _channels.Count == 0) return;
            var uid = supabase.RequireUser();
            var channel = supabase.Client.Realtime.Channel($"announcements:{id}");
            channel.OnPostgresChange((_, change) =>
            {
                var row = change.Model<AnnouncementRow>();
                if (row is null) return;
                var mine = row.AuthorId == uid;
                var author = social.FindCachedPlayer(row.AuthorId)?.DisplayName ?? "A teammate";
                if (!mine && settings.NotificationsEnabled) ReminderService.ShowAnnouncement(author, row.Body);
                WeakReferenceMessenger.Default.Send(new AnnouncementPostedMessage(row.TeamId, author, row.Body, mine));
            }, ListenType.Inserts, new PostgresChangesFilter { Schema = "public", Table = "announcements", Filter = $"team_id=eq.{id}" });
            await channel.Subscribe();
            _teamChannel = channel;
        }
        catch (Exception ex)
        {
            Log.Error("Realtime announcements subscribe failed", ex);
        }
    }

    public void Stop()
    {
        try
        {
            _teamChannel?.Unsubscribe();
            _teamChannel = null;
            _teamId = null;
            foreach (var c in _channels) c.Unsubscribe();
            _channels.Clear();
            supabase.Client.Realtime.Disconnect();
        }
        catch (Exception ex)
        {
            Log.Error("Realtime stop failed", ex);
        }
    }

    private async Task Subscribe(string name, string table, Guid uid)
    {
        var channel = supabase.Client.Realtime.Channel(name);
        channel.OnPostgresChange((_, _) => WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: true)),
            ListenType.All, new PostgresChangesFilter { Schema = "public", Table = table, Filter = $"user_id=eq.{uid}" });
        await channel.Subscribe();
        _channels.Add(channel);
    }
}
