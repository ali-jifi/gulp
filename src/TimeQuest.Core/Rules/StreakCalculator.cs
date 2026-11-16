using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

/// <summary>Quest outcomes for one local day. Total includes skipped, missed and still-scheduled quests.</summary>
public sealed record DayOutcome(DateOnly Date, int Total, int Completed)
{
    public bool HasQuests => Total > 0;
    public double CompletionRate => Total == 0 ? 0 : (double)Completed / Total;
    /// <summary>A day counts toward the streak at 70% or more completed.</summary>
    public bool Counts => Total > 0 && Completed * 10 >= Total * 7;
}

public static class StreakCalculator
{
    /// <summary>Groups quests by their stored LocalDate, or the local date of their start in <paramref name="tz"/>.</summary>
    public static IReadOnlyList<DayOutcome> Summarize(IEnumerable<QuestInstance> quests, TimeZoneInfo tz) =>
        quests.GroupBy(q => q.LocalDate ?? TimeZones.LocalDate(q.StartsAt, tz))
              .OrderBy(g => g.Key)
              .Select(g => new DayOutcome(g.Key, g.Count(), g.Count(q => q.Status == QuestStatus.Completed)))
              .ToList();

    /// <summary>
    /// Consecutive counting days ending today. Days without quests are skipped (neither count nor break).
    /// Today counts if it already qualifies but never breaks the streak, since it is still in progress.
    /// </summary>
    public static int CurrentStreak(IEnumerable<DayOutcome> days, DateOnly today)
    {
        var byDate = days.Where(d => d.Date <= today && d.HasQuests).ToDictionary(d => d.Date);
        var streak = 0;
        foreach (var day in byDate.Values.OrderByDescending(d => d.Date))
        {
            if (day.Counts) streak++;
            else if (day.Date != today) break;
        }
        return streak;
    }

    public static int CurrentStreak(IEnumerable<QuestInstance> quests, TimeZoneInfo tz, DateTimeOffset now) =>
        CurrentStreak(Summarize(quests, tz), TimeZones.LocalDate(now, tz));
}
