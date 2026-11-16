using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public static class QuestGenerator
{
    /// <summary>
    /// Expands active recurring blocks into dated quests for every date in [from, to] (inclusive), ordered by start.
    /// Start times are local to <paramref name="tz"/>; durations are real elapsed minutes, so a block spanning a DST
    /// change keeps its length. See <see cref="TimeZones.ToUtc"/> for skipped/ambiguous local times.
    /// </summary>
    public static IReadOnlyList<ScheduledQuest> Generate(IEnumerable<ScheduleBlock> blocks, DateOnly from, DateOnly to, TimeZoneInfo tz)
    {
        var active = blocks.Where(b => b.Active).ToList();
        var result = new List<ScheduledQuest>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var weekday = IsoWeekday.Of(date);
            foreach (var block in active.Where(b => b.Weekday == weekday))
            {
                var start = TimeZones.ToUtc(date, block.StartTime, tz);
                result.Add(new ScheduledQuest(block.Id, block.Title, block.Category, start, start.AddMinutes(block.DurationMin)));
            }
        }
        return result.OrderBy(q => q.StartsAt).ThenBy(q => q.BlockId).ToList();
    }

    /// <summary>Quests from today's local date through the 14-day horizon.</summary>
    public static IReadOnlyList<ScheduledQuest> GenerateAhead(IEnumerable<ScheduleBlock> blocks, DateTimeOffset now, TimeZoneInfo tz, int days = Defaults.QuestHorizonDays)
    {
        var today = TimeZones.LocalDate(now, tz);
        return Generate(blocks, today, today.AddDays(days - 1), tz);
    }
}
