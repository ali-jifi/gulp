namespace TimeQuest.Core.Rules;

/// <summary>A local week: Monday 00:00 (inclusive) to next Monday 00:00 (exclusive), as UTC instants.</summary>
public sealed record WeekRange(DateOnly StartDate, DateTimeOffset Start, DateTimeOffset End)
{
    public DateOnly EndDate => StartDate.AddDays(6);
    public bool Contains(DateTimeOffset instant) => instant >= Start && instant < End;
    public IEnumerable<DateOnly> Dates => Enumerable.Range(0, 7).Select(StartDate.AddDays);
}

public static class WeekMath
{
    /// <summary>The Monday on or before the given date.</summary>
    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>The local week containing <paramref name="now"/>. Also the leaderboard week (resets Monday 00:00 local).</summary>
    public static WeekRange CurrentWeek(DateTimeOffset now, TimeZoneInfo tz) => WeekOf(TimeZones.LocalDate(now, tz), tz);

    public static WeekRange WeekOf(DateOnly date, TimeZoneInfo tz)
    {
        var start = WeekStart(date);
        return new WeekRange(start, TimeZones.ToUtc(start, TimeOnly.MinValue, tz), TimeZones.ToUtc(start.AddDays(7), TimeOnly.MinValue, tz));
    }

    public static WeekRange LeaderboardWeek(DateTimeOffset now, TimeZoneInfo tz) => CurrentWeek(now, tz);
}
