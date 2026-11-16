using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class QuestGeneratorTests
{
    private static readonly TimeZoneInfo Chicago = TimeZones.Find("America/Chicago");
    private static readonly Guid User = Guid.NewGuid();

    private static ScheduleBlock Block(int weekday, int h, int m, int dur, Category cat = Category.Game, bool active = true) =>
        new(Guid.NewGuid(), User, $"{cat} {weekday}", cat, weekday, new TimeOnly(h, m), dur, Active: active);

    private static DateTimeOffset Utc(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, TimeSpan.Zero);

    [Fact]
    public void ExpandsOnMatchingWeekdays()
    {
        var mon = Block(1, 18, 0, 60);
        var wed = Block(3, 9, 30, 45, Category.Physical);
        // Mon Nov 16 .. Sun Nov 29 2026 (CST, UTC-6)
        var quests = QuestGenerator.Generate([mon, wed], new(2026, 11, 16), new(2026, 11, 29), Chicago);
        Assert.Equal(4, quests.Count);
        Assert.Equal(Utc(2026, 11, 17, 0, 0), quests[0].StartsAt);
        Assert.Equal(Utc(2026, 11, 17, 1, 0), quests[0].EndsAt);
        Assert.Equal(Utc(2026, 11, 18, 15, 30), quests[1].StartsAt);
        Assert.Equal(45, quests[1].DurationMin);
        Assert.All(quests, q => Assert.Null(q.QuestId));
        Assert.All(quests, q => Assert.Equal(TimeSpan.Zero, q.StartsAt.Offset));
        Assert.Equal(quests.OrderBy(q => q.StartsAt), quests);
    }

    [Fact]
    public void SkipsInactiveBlocks() =>
        Assert.Empty(QuestGenerator.Generate([Block(1, 9, 0, 60, active: false)], new(2026, 11, 16), new(2026, 11, 22), Chicago));

    [Fact]
    public void EmptyWhenRangeReversed() =>
        Assert.Empty(QuestGenerator.Generate([Block(1, 9, 0, 60)], new(2026, 11, 22), new(2026, 11, 16), Chicago));

    [Fact]
    public void KeepsLocalWallClockAcrossDst()
    {
        // Saturday 18:00 local: CDT (UTC-5) on Oct 31, CST (UTC-6) on Nov 7.
        var quests = QuestGenerator.Generate([Block(6, 18, 0, 60)], new(2026, 10, 31), new(2026, 11, 7), Chicago);
        Assert.Equal([Utc(2026, 10, 31, 23, 0), Utc(2026, 11, 8, 0, 0)], quests.Select(q => q.StartsAt));
    }

    [Fact]
    public void SpringForwardGapShiftsForward()
    {
        // Sunday 02:30 does not exist on Mar 8 2026 in Chicago; it becomes 03:30 CDT (08:30Z).
        var quests = QuestGenerator.Generate([Block(7, 2, 30, 60)], new(2026, 3, 1), new(2026, 3, 15), Chicago);
        Assert.Equal([Utc(2026, 3, 1, 8, 30), Utc(2026, 3, 8, 8, 30), Utc(2026, 3, 15, 7, 30)], quests.Select(q => q.StartsAt));
        Assert.Equal(new TimeOnly(3, 30), TimeOnly.FromDateTime(TimeZones.ToLocal(quests[1].StartsAt, Chicago).DateTime));
    }

    [Fact]
    public void FallBackAmbiguousUsesFirstOccurrence()
    {
        // Sunday 01:30 happens twice on Nov 1 2026; use the first (CDT, 06:30Z).
        var quests = QuestGenerator.Generate([Block(7, 1, 30, 60)], new(2026, 10, 25), new(2026, 11, 8), Chicago);
        Assert.Equal([Utc(2026, 10, 25, 6, 30), Utc(2026, 11, 1, 6, 30), Utc(2026, 11, 8, 7, 30)], quests.Select(q => q.StartsAt));
    }

    [Fact]
    public void DurationIsElapsedTimeAcrossTransition()
    {
        var q = QuestGenerator.Generate([Block(7, 1, 0, 120)], new(2026, 3, 8), new(2026, 3, 8), Chicago).Single();
        Assert.Equal(Utc(2026, 3, 8, 7, 0), q.StartsAt);
        Assert.Equal(120, q.DurationMin);
    }

    [Fact]
    public void SouthernHemisphereZone()
    {
        // Sydney: DST ends Apr 5 2026 (03:00 AEDT -> 02:00 AEST); 02:30 is ambiguous -> first occurrence (+11).
        var sydney = TimeZones.Find("Australia/Sydney");
        var q = QuestGenerator.Generate([Block(7, 2, 30, 30)], new(2026, 4, 5), new(2026, 4, 5), sydney).Single();
        Assert.Equal(Utc(2026, 4, 4, 15, 30), q.StartsAt);
    }

    [Fact]
    public void GenerateAheadCoversFourteenDays()
    {
        var blocks = Enumerable.Range(1, 7).Select(d => Block(d, 12, 0, 30)).ToList();
        var now = Utc(2026, 11, 15, 20, 0); // Sunday 14:00 CST
        var quests = QuestGenerator.GenerateAhead(blocks, now, Chicago);
        Assert.Equal(14, quests.Count);
        Assert.Equal(new DateOnly(2026, 11, 15), TimeZones.LocalDate(quests[0].StartsAt, Chicago));
        Assert.Equal(new DateOnly(2026, 11, 28), TimeZones.LocalDate(quests[^1].StartsAt, Chicago));
    }
}

public class WeekMathTests
{
    private static readonly TimeZoneInfo Chicago = TimeZones.Find("America/Chicago");

    [Theory]
    [InlineData("2026-11-15", "2026-11-09")] // Sunday
    [InlineData("2026-11-09", "2026-11-09")] // Monday
    [InlineData("2026-11-11", "2026-11-09")]
    [InlineData("2027-01-01", "2026-12-28")]
    public void WeekStart(string date, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), WeekMath.WeekStart(DateOnly.Parse(date)));

    [Fact]
    public void CurrentWeekUsesLocalDate()
    {
        // Mon Nov 16 03:00Z is still Sunday Nov 15 21:00 in Chicago.
        var w = WeekMath.CurrentWeek(new DateTimeOffset(2026, 11, 16, 3, 0, 0, TimeSpan.Zero), Chicago);
        Assert.Equal(new DateOnly(2026, 11, 9), w.StartDate);
        Assert.Equal(new DateOnly(2026, 11, 15), w.EndDate);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 6, 0, 0, TimeSpan.Zero), w.Start);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 6, 0, 0, TimeSpan.Zero), w.End);
        Assert.Equal(7, w.Dates.Count());
    }

    [Fact]
    public void LeaderboardResetsMondayMidnightLocal()
    {
        var mondayMidnight = new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.FromHours(-6));
        var before = WeekMath.LeaderboardWeek(mondayMidnight.AddTicks(-1), Chicago);
        var after = WeekMath.LeaderboardWeek(mondayMidnight, Chicago);
        Assert.Equal(before.End, after.Start);
        Assert.Equal(mondayMidnight, after.Start);
        Assert.False(before.Contains(mondayMidnight));
        Assert.True(after.Contains(mondayMidnight));
    }

    [Fact]
    public void FallBackWeekIs169Hours()
    {
        var w = WeekMath.WeekOf(new DateOnly(2026, 11, 1), Chicago);
        Assert.Equal(new DateOnly(2026, 10, 26), w.StartDate);
        Assert.Equal(TimeSpan.FromHours(169), w.End - w.Start);
    }

    [Fact]
    public void SpringForwardWeekIs167Hours()
    {
        var w = WeekMath.WeekOf(new DateOnly(2026, 3, 8), Chicago);
        Assert.Equal(new DateOnly(2026, 3, 2), w.StartDate);
        Assert.Equal(TimeSpan.FromHours(167), w.End - w.Start);
    }
}
