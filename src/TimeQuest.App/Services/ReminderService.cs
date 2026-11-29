using Microsoft.Toolkit.Uwp.Notifications;
using TimeQuest.App.Data;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;
using Windows.UI.Notifications;

namespace TimeQuest.App.Services;

/// <summary>A planned reminder plus the quest a break belongs to (needed for /ack-break).</summary>
public sealed record PlannedReminder(Reminder Reminder, Guid? QuestId)
{
    public string Id => Reminder.Id;
    public bool IsBreak => Reminder.Kind == ReminderKind.Break;
    public string WhenText => Reminder.FireAt.ToLocalTime().ToString("ddd HH:mm");
}

public enum ReminderAction { Open, Start, Snooze, Ack, Dismiss }

/// <summary>
/// Schedules Windows toasts for the next 48h with ReminderPlanner (FR-10..12) and drives in-app banners.
/// Toasts use ToastNotificationManagerCompat, which supports scheduled toasts and activation for unpackaged apps
/// (it registers an AUMID + COM activator under HKCU). Rescheduling diffs by tag, so it is idempotent.
/// </summary>
public sealed class ReminderService(LocalCache cache, LocalSettings settings, IAnalytics analytics)
{
    private const string Group = "tq";
    private const string SnoozeSuffix = ":snz";
    private static readonly TimeSpan MissedWindow = TimeSpan.FromHours(12);

    private List<PlannedReminder> _plan = [];
    private Guid _uid;

    /// <summary>Raised (on the caller's thread of <see cref="Tick"/>) when a reminder's time arrives while the app is open.</summary>
    public event EventHandler<PlannedReminder>? ReminderDue;

    public IReadOnlyList<PlannedReminder> Plan => _plan;

    public void Load(Guid uid)
    {
        _uid = uid;
        _plan = cache.Get<List<PlannedReminder>>($"reminders:{uid}") ?? [];
    }

    public void Reschedule(IEnumerable<QuestInstance> quests, Profile profile, DateTimeOffset now)
    {
        _uid = profile.Id;
        var scheduled = quests.Where(q => q.Title is not null && q.Category is not null).Select(ScheduledQuest.From).ToList();
        var planned = ReminderPlanner.Plan(scheduled, profile, now)
            .Select(r => new PlannedReminder(r, r.QuestId ?? OwnerQuest(scheduled, r)))
            .ToList();

        // Keep recent past and snoozed reminders so the banner/missed list survive a reschedule.
        var keep = _plan.Where(p => p.Reminder.FireAt > now - MissedWindow && (p.Reminder.FireAt <= now || p.Id.EndsWith(SnoozeSuffix)))
            .Where(p => planned.All(n => n.Id != p.Id));
        _plan = keep.Concat(planned).OrderBy(p => p.Reminder.FireAt).ToList();
        cache.Put($"reminders:{_uid}", _plan);

        if (settings.NotificationsEnabled) SyncToasts(now);
        else ClearToasts();
    }

    /// <summary>Called by a UI timer: raises ReminderDue once per reminder whose time has come.</summary>
    public void Tick(DateTimeOffset now)
    {
        var fired = FiredSet();
        var due = _plan.Where(p => p.Reminder.FireAt <= now && p.Reminder.FireAt > now - TimeSpan.FromMinutes(15) && !fired.Contains(p.Id)).ToList();
        foreach (var p in due)
        {
            fired.Add(p.Id);
            if (p.IsBreak) analytics.Capture(AnalyticsEvents.BreakFired, new Dictionary<string, object?> { ["reminder_id"] = p.Id });
        }
        // Breaks that fired while the app was closed still count for the H3 metric.
        foreach (var p in _plan.Where(p => p.IsBreak && p.Reminder.FireAt <= now && !fired.Contains(p.Id)))
        {
            fired.Add(p.Id);
            analytics.Capture(AnalyticsEvents.BreakFired, new Dictionary<string, object?> { ["reminder_id"] = p.Id, ["app_closed"] = true });
        }
        cache.Put($"fired:{_uid}", fired.Where(id => _plan.Any(p => p.Id == id)).ToList());
        foreach (var p in due) ReminderDue?.Invoke(this, p);
    }

    /// <summary>Reminders that fired in the last 12h and were not acted on (e.g. held during a fullscreen game).</summary>
    public IReadOnlyList<PlannedReminder> Missed(DateTimeOffset now)
    {
        var handled = HandledSet();
        return _plan.Where(p => p.Reminder.FireAt <= now && p.Reminder.FireAt > now - MissedWindow && !handled.Contains(p.Id))
            .OrderByDescending(p => p.Reminder.FireAt).ToList();
    }

    public void MarkHandled(string reminderId)
    {
        var handled = HandledSet();
        handled.Add(reminderId);
        cache.Put($"handled:{_uid}", handled.Where(id => _plan.Any(p => p.Id == id) || id.EndsWith(SnoozeSuffix)).ToList());
    }

    public PlannedReminder? Find(string id) => _plan.FirstOrDefault(p => p.Id == id);

    public PlannedReminder Snooze(PlannedReminder p, DateTimeOffset now)
    {
        MarkHandled(p.Id);
        var snoozed = p with { Reminder = ReminderPlanner.Snooze(p.Reminder with { Id = p.Id.Replace(SnoozeSuffix, "") }, now) };
        _plan.RemoveAll(x => x.Id == snoozed.Id);
        _plan.Add(snoozed);
        var handled = HandledSet();
        handled.Remove(snoozed.Id);
        cache.Put($"handled:{_uid}", handled.ToList());
        var fired = FiredSet();
        fired.Remove(snoozed.Id);
        cache.Put($"fired:{_uid}", fired.ToList());
        cache.Put($"reminders:{_uid}", _plan);
        if (settings.NotificationsEnabled) TryAdd(ToastNotificationManagerCompat.CreateToastNotifier(), snoozed, now);
        return snoozed;
    }

    public static NotificationSetting NotificationSetting()
    {
        try { return ToastNotificationManagerCompat.CreateToastNotifier().Setting; }
        catch (Exception ex) { Log.Error("Reading notification setting failed", ex); return Windows.UI.Notifications.NotificationSetting.DisabledForApplication; }
    }

    public static void ShowTest()
    {
        new ToastContentBuilder()
            .AddText("TimeQuest notifications are on")
            .AddText("You'll get a reminder before each quest and at each break.")
            .Show();
    }

    /// <summary>Immediate toast for a teammate's announcement; clicking it just opens the app.</summary>
    public static void ShowAnnouncement(string author, string body)
    {
        try
        {
            new ToastContentBuilder().AddArgument("action", "Announcement").AddText($"{author} posted to your team").AddText(body).Show();
        }
        catch (Exception ex)
        {
            Log.Error("Announcement toast failed", ex);
        }
    }

    public void ClearToasts()
    {
        try
        {
            var notifier = ToastNotificationManagerCompat.CreateToastNotifier();
            foreach (var t in notifier.GetScheduledToastNotifications().Where(t => t.Group == Group)) notifier.RemoveFromSchedule(t);
        }
        catch (Exception ex)
        {
            Log.Error("Clearing toasts failed", ex);
        }
    }

    private void SyncToasts(DateTimeOffset now)
    {
        try
        {
            var notifier = ToastNotificationManagerCompat.CreateToastNotifier();
            var future = _plan.Where(p => p.Reminder.FireAt > now.AddSeconds(5)).ToDictionary(p => p.Id);
            var existing = notifier.GetScheduledToastNotifications().Where(t => t.Group == Group).ToList();
            var kept = new HashSet<string>();
            foreach (var t in existing)
            {
                if (future.TryGetValue(t.Tag, out var p) && t.DeliveryTime == p.Reminder.FireAt && t.Content.GetXml() == Build(p).GetXml())
                    kept.Add(t.Tag);
                else
                    notifier.RemoveFromSchedule(t);
            }
            var added = 0;
            foreach (var p in future.Values.Where(p => !kept.Contains(p.Id)))
                if (TryAdd(notifier, p, now)) added++;
            Log.Info($"Toasts: {kept.Count} kept, {added} added, {existing.Count - kept.Count} removed");
        }
        catch (Exception ex)
        {
            Log.Error("Scheduling toasts failed", ex);
        }
    }

    private static bool TryAdd(ToastNotifierCompat notifier, PlannedReminder p, DateTimeOffset now)
    {
        if (p.Reminder.FireAt <= now.AddSeconds(5)) return false;
        try
        {
            notifier.AddToSchedule(new ScheduledToastNotification(Build(p), p.Reminder.FireAt) { Tag = p.Id, Group = Group });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Adding toast {p.Id} failed", ex);
            return false;
        }
    }

    private static Windows.Data.Xml.Dom.XmlDocument Build(PlannedReminder p)
    {
        var r = p.Reminder;
        var b = new ToastContentBuilder()
            .AddArgument("action", nameof(ReminderAction.Open))
            .AddArgument("rid", r.Id)
            .AddText(r.Title)
            .AddText(r.Body);
        if (p.QuestId is { } q) b.AddArgument("qid", q.ToString());

        var primary = new ToastButton().SetContent(p.IsBreak ? "Done" : "Start")
            .AddArgument("action", p.IsBreak ? nameof(ReminderAction.Ack) : nameof(ReminderAction.Start));
        var snooze = new ToastButton().SetContent("Snooze 10 min").AddArgument("action", nameof(ReminderAction.Snooze));
        if (p.IsBreak) primary.SetBackgroundActivation();
        snooze.SetBackgroundActivation();
        return b.AddButton(primary).AddButton(snooze).GetXml();
    }

    private static Guid? OwnerQuest(IEnumerable<ScheduledQuest> quests, Reminder r) =>
        quests.Where(q => q.BlockId == r.BlockId && q.StartsAt <= r.EventStartsAt)
            .OrderByDescending(q => q.StartsAt).Select(q => q.QuestId).FirstOrDefault();

    private HashSet<string> FiredSet() => [.. cache.Get<List<string>>($"fired:{_uid}") ?? []];

    private HashSet<string> HandledSet() => [.. cache.Get<List<string>>($"handled:{_uid}") ?? []];
}
