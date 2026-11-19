namespace TimeQuest.Core.Rules;

/// <summary>When the app asks for the daily sleep log and the weekly check-in.</summary>
public static class PromptSchedule
{
    /// <summary>Once per local day: on the first open of a day not already prompted.</summary>
    public static bool ShouldPromptSleep(DateOnly today, DateOnly? lastPrompted) => lastPrompted != today;

    /// <summary>Once per week: on the first open on or after Monday, i.e. in a week not already prompted.</summary>
    public static bool ShouldPromptCheckin(DateOnly today, DateOnly? lastPrompted) =>
        lastPrompted is not { } last || WeekMath.WeekStart(last) != WeekMath.WeekStart(today);

    /// <summary>The check-in asked on the first open of a week is about the week that just ended (its Monday).</summary>
    public static DateOnly CheckinWeekFor(DateOnly today) => WeekMath.WeekStart(today).AddDays(-7);
}

public sealed record SleepInstants(DateTimeOffset BedAt, DateTimeOffset WakeAt)
{
    public TimeSpan Duration => WakeAt - BedAt;
}

public static class SleepMath
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(16);

    /// <summary>
    /// sleep_logs bed_at/wake_at (UTC) for a night ending on <paramref name="wakeDate"/> (local). A bed time at or after the
    /// wake time is taken as the previous evening. Null when the night is empty or longer than 16 h (server constraint).
    /// </summary>
    public static SleepInstants? ToInstants(DateOnly wakeDate, TimeOnly bed, TimeOnly wake, TimeZoneInfo tz)
    {
        var bedDate = bed >= wake ? wakeDate.AddDays(-1) : wakeDate;
        var result = new SleepInstants(TimeZones.ToUtc(bedDate, bed, tz), TimeZones.ToUtc(wakeDate, wake, tz));
        return result.Duration > TimeSpan.Zero && result.Duration <= MaxDuration ? result : null;
    }
}

public enum Trend { None, Better, Worse, Same }

/// <summary>Week-over-week deltas of the weekly review, shown with arrows.</summary>
public static class ReviewMath
{
    /// <summary>Whether a delta is good news; <paramref name="higherIsBetter"/> false for fatigue/soreness.</summary>
    public static Trend TrendOf(double? delta, bool higherIsBetter = true) => delta switch
    {
        null => Trend.None,
        0d => Trend.Same,
        > 0d =>higherIsBetter ? Trend.Better : Trend.Worse,
        _ => higherIsBetter ? Trend.Worse : Trend.Better,
    };

    /// <summary>"▲ 6 pts", "▼ 0.6", "= 0", or "" without a previous week.</summary>
    public static string DeltaText(double? delta, string unit = "")
    {
        if (delta is not { } d) return "";
        var arrow = d > 0 ? "▲" : d < 0 ? "▼" : "=";
        var value = Math.Abs(d).ToString(d % 1 == 0 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture);
        return unit.Length == 0 ? $"{arrow} {value}" : $"{arrow} {value} {unit}";
    }

    /// <summary>402.5 -> "6 h 43 m".</summary>
    public static string Duration(double? minutes)
    {
        if (minutes is not { } m) return "-";
        var total = (int)Math.Round(m, MidpointRounding.AwayFromZero);
        return total >= 60 ? $"{total / 60} h {total % 60:00} m" : $"{total} m";
    }
}
