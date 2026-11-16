using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public enum BlockError { InvalidWeekday, DurationOutOfRange, EndsAfterMidnight }

public sealed record BlockOverlap(IBlock First, IBlock Second);

public sealed record ScreenTimeWarning(int Weekday, int ScheduledMin, int CapMin)
{
    public int OverByMin => ScheduledMin - CapMin;
}

public sealed record ScheduleValidationResult(
    IReadOnlyDictionary<Guid, IReadOnlyList<BlockError>> InvalidBlocks,
    IReadOnlyList<BlockOverlap> Overlaps,
    IReadOnlyList<ScreenTimeWarning> ScreenTimeWarnings)
{
    /// <summary>True when no block is invalid. Overlaps and screen-time are warnings only (FR-2, FR-9).</summary>
    public bool IsValid => InvalidBlocks.Count == 0;
    public bool HasWarnings => Overlaps.Count > 0 || ScreenTimeWarnings.Count > 0;
}

/// <summary>Validation for blocks. Inactive ScheduleBlocks are ignored by the collection checks.</summary>
public static class ScheduleValidator
{
    public const int MinutesPerDay = 24 * 60;

    public static IReadOnlyList<BlockError> ValidateBlock(IBlock block)
    {
        var errors = new List<BlockError>();
        if (!IsoWeekday.IsValid(block.Weekday)) errors.Add(BlockError.InvalidWeekday);
        if (block.DurationMin is < Defaults.MinBlockDurationMin or > Defaults.MaxBlockDurationMin) errors.Add(BlockError.DurationOutOfRange);
        if (block.EndMinute() > MinutesPerDay) errors.Add(BlockError.EndsAfterMidnight);
        return errors;
    }

    /// <summary>Pairs of blocks on the same weekday whose times intersect. Touching blocks do not overlap.</summary>
    public static IReadOnlyList<BlockOverlap> FindOverlaps(IEnumerable<IBlock> blocks)
    {
        var result = new List<BlockOverlap>();
        foreach (var day in Active(blocks).GroupBy(b => b.Weekday).OrderBy(g => g.Key))
        {
            var sorted = day.OrderBy(b => b.StartMinute()).ThenBy(b => b.Id).ToList();
            for (var i = 0; i < sorted.Count; i++)
                for (var j = i + 1; j < sorted.Count && sorted[j].StartMinute() < sorted[i].EndMinute(); j++)
                    result.Add(new BlockOverlap(sorted[i], sorted[j]));
        }
        return result;
    }

    /// <summary>Overlaps involving one block, e.g. while dragging it.</summary>
    public static IReadOnlyList<IBlock> OverlapsWith(IBlock block, IEnumerable<IBlock> others) =>
        Active(others).Where(o => o.Id != block.Id && o.Weekday == block.Weekday
                                  && o.StartMinute() < block.EndMinute() && block.StartMinute() < o.EndMinute()).ToList();

    /// <summary>Screen-time minutes (Game + Mechanics + Review) per ISO weekday 1..7.</summary>
    public static IReadOnlyDictionary<int, int> ScreenMinutesByWeekday(IEnumerable<IBlock> blocks)
    {
        var totals = Enumerable.Range(1, 7).ToDictionary(d => d, _ => 0);
        foreach (var b in Active(blocks).Where(b => b.Category.CountsTowardScreenTime() && totals.ContainsKey(b.Weekday)))
            totals[b.Weekday] += b.DurationMin;
        return totals;
    }

    /// <summary>Weekdays whose screen-time exceeds the cap. A cap of 0 or less disables the check.</summary>
    public static IReadOnlyList<ScreenTimeWarning> CheckScreenTime(IEnumerable<IBlock> blocks, int dailyCapMin)
    {
        if (dailyCapMin <= 0) return [];
        return ScreenMinutesByWeekday(blocks)
            .Where(kv => kv.Value > dailyCapMin)
            .OrderBy(kv => kv.Key)
            .Select(kv => new ScreenTimeWarning(kv.Key, kv.Value, dailyCapMin))
            .ToList();
    }

    public static ScheduleValidationResult Validate(IEnumerable<IBlock> blocks, int dailyCapMin)
    {
        var list = Active(blocks).ToList();
        var invalid = new Dictionary<Guid, IReadOnlyList<BlockError>>();
        foreach (var b in list)
        {
            var errors = ValidateBlock(b);
            if (errors.Count > 0) invalid[b.Id] = errors;
        }
        return new ScheduleValidationResult(invalid, FindOverlaps(list), CheckScreenTime(list, dailyCapMin));
    }

    public static ScheduleValidationResult Validate(IEnumerable<IBlock> blocks, Profile profile) => Validate(blocks, profile.DailyScreenCapMin);

    private static IEnumerable<IBlock> Active(IEnumerable<IBlock> blocks) => blocks.Where(b => b is not ScheduleBlock { Active: false });
}
