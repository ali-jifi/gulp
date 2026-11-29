using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

/// <summary>Monthly seasons in the player's time zone; tier by qualifying days (a day with quests and 70%+ completed).</summary>
public static class SeasonRules
{
    /// <summary>Fewest qualifying days for each tier.</summary>
    public static int MinDays(SeasonTier tier) => tier switch
    {
        SeasonTier.Bronze => 0,
        SeasonTier.Silver => 8,
        SeasonTier.Gold => 14,
        SeasonTier.Platinum => 20,
        SeasonTier.Diamond => 26,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    public static SeasonTier TierFor(int qualifyingDays) =>
        Enum.GetValues<SeasonTier>().Last(t => Math.Max(0, qualifyingDays) >= MinDays(t));

    public static SeasonTier? NextTier(SeasonTier tier) => tier == SeasonTier.Diamond ? null : tier + 1;

    /// <summary>Qualifying days still needed for the next tier; null at Diamond.</summary>
    public static int? DaysToNext(int qualifyingDays) =>
        NextTier(TierFor(qualifyingDays)) is { } next ? MinDays(next) - Math.Max(0, qualifyingDays) : null;

    /// <summary>0..1 progress from the current tier to the next (1 at Diamond).</summary>
    public static double ProgressToNext(int qualifyingDays)
    {
        var tier = TierFor(qualifyingDays);
        if (NextTier(tier) is not { } next) return 1;
        return (double)(Math.Max(0, qualifyingDays) - MinDays(tier)) / (MinDays(next) - MinDays(tier));
    }

    public static int CoinReward(SeasonTier tier) => tier switch
    {
        SeasonTier.Bronze => 0,
        SeasonTier.Silver => 25,
        SeasonTier.Gold => 50,
        SeasonTier.Platinum => 100,
        SeasonTier.Diamond => 200,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    /// <summary>The season frame granted when a month ends ("season_gold").</summary>
    public static string FrameItemId(SeasonTier tier) => $"season_{DbEnum.ToDb(tier)}";

    /// <summary>Season id "YYYY-MM" of a local date.</summary>
    public static string SeasonId(DateOnly localDate) => $"{localDate.Year:D4}-{localDate.Month:D2}";

    public static DateOnly EndsOn(DateOnly localDate) => new(localDate.Year, localDate.Month, DateTime.DaysInMonth(localDate.Year, localDate.Month));

    public static int QualifyingDays(IEnumerable<DayOutcome> days, string seasonId) =>
        days.Count(d => d.Counts && SeasonId(d.Date) == seasonId);
}
