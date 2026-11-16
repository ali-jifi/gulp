using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public enum ReminderKind { QuestStart, Break }

/// <summary>
/// A notification to schedule on the device. Id is stable across rebuilds (max ~50 chars, fits a toast tag),
/// so the app can diff by Id to reschedule idempotently.
/// </summary>
public sealed record Reminder(
    string Id,
    ReminderKind Kind,
    DateTimeOffset FireAt,
    string Title,
    string Body,
    Guid BlockId,
    Guid? QuestId,
    DateTimeOffset EventStartsAt,
    BreakPrompt? Prompt = null);

public sealed record ReminderSettings(
    int LeadMin = Defaults.ReminderLeadMin,
    int BreakEveryMin = Defaults.BreakEveryMin,
    int BreakLenMin = Defaults.BreakLenMin)
{
    public static ReminderSettings From(Profile p) => new(p.ReminderLeadMin, p.BreakEveryMin, p.BreakLenMin);
}

public static class ReminderPlanner
{
    public static readonly TimeSpan DefaultHorizon = TimeSpan.FromHours(48);
    public const int SnoozeMinutes = 10;

    public static int ClampLead(int minutes) => Math.Clamp(minutes, 0, Defaults.ReminderLeadMinCeiling);

    public static string QuestReminderId(Guid blockId, DateTimeOffset startsAt) => $"quest:{blockId:N}:{startsAt.ToUnixTimeSeconds()}";

    public static IReadOnlyList<Reminder> Plan(IEnumerable<ScheduledQuest> quests, Profile profile, DateTimeOffset now, TimeSpan? horizon = null) =>
        Plan(quests, ReminderSettings.From(profile), now, horizon);

    /// <summary>
    /// Quest-start reminders (lead minutes before start, scheduled quests only) and break reminders
    /// that fire in [now, now + horizon), ordered by fire time. Pass quests already in progress too,
    /// so breaks later in a running session are included.
    /// </summary>
    public static IReadOnlyList<Reminder> Plan(IEnumerable<ScheduledQuest> quests, ReminderSettings settings, DateTimeOffset now, TimeSpan? horizon = null)
    {
        var until = now + (horizon ?? DefaultHorizon);
        var lead = ClampLead(settings.LeadMin);
        var list = quests.ToList();
        var result = new List<Reminder>();

        foreach (var q in list.Where(q => q.Status == QuestStatus.Scheduled))
        {
            var fireAt = q.StartsAt.AddMinutes(-lead);
            if (fireAt < now || fireAt >= until) continue;
            var body = lead == 0 ? $"{q.Category} quest starting now" : $"{q.Category} quest starts in {lead} min";
            result.Add(new Reminder(QuestReminderId(q.BlockId, q.StartsAt), ReminderKind.QuestStart, fireAt, q.Title, body, q.BlockId, q.QuestId, q.StartsAt));
        }

        foreach (var b in BreakScheduler.Schedule(list, settings.BreakEveryMin, settings.BreakLenMin))
        {
            if (b.StartsAt < now || b.StartsAt >= until) continue;
            var minutes = (int)(b.EndsAt - b.StartsAt).TotalMinutes;
            result.Add(new Reminder(b.Id, ReminderKind.Break, b.StartsAt, b.Prompt.Title, $"{b.Prompt.Text} ({minutes} min)", b.BlockId, null, b.StartsAt, b.Prompt));
        }

        return result.OrderBy(r => r.FireAt).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Re-fires a reminder 10 minutes from now with a distinct id.</summary>
    public static Reminder Snooze(Reminder reminder, DateTimeOffset now) =>
        reminder with { Id = $"{reminder.Id}:snz", FireAt = now.AddMinutes(SnoozeMinutes) };
}
