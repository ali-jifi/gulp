using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class ModelTests
{
    [Theory]
    [InlineData(1, DayOfWeek.Monday)]
    [InlineData(6, DayOfWeek.Saturday)]
    [InlineData(7, DayOfWeek.Sunday)]
    public void IsoWeekday_RoundTrips(int iso, DayOfWeek day)
    {
        Assert.Equal(day, IsoWeekday.ToDayOfWeek(iso));
        Assert.Equal(iso, IsoWeekday.FromDayOfWeek(day));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void IsoWeekday_RejectsOutOfRange(int iso) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => IsoWeekday.ToDayOfWeek(iso));

    [Fact]
    public void IsoWeekday_OfDate() => Assert.Equal(7, IsoWeekday.Of(new DateOnly(2026, 11, 15)));

    [Theory]
    [InlineData(XpKind.BalanceBonus, "balance_bonus")]
    [InlineData(XpKind.Quest, "quest")]
    [InlineData(Category.Mechanics, "Mechanics")]
    [InlineData(Category.Game, "Game")]
    public void DbEnum_ToDb(object value, string expected) =>
        Assert.Equal(expected, value switch
        {
            XpKind k => DbEnum.ToDb(k),
            Category c => DbEnum.ToDb(c),
            _ => throw new InvalidOperationException(),
        });

    [Fact]
    public void DbEnum_Parse()
    {
        Assert.Equal(XpKind.StreakBonus, DbEnum.Parse<XpKind>("streak_bonus"));
        Assert.Equal(QuestStatus.Missed, DbEnum.Parse<QuestStatus>("missed"));
        Assert.Equal(UserRole.Coach, DbEnum.Parse<UserRole>("coach"));
        Assert.False(DbEnum.TryParse<Category>("1", out _));
        Assert.False(DbEnum.TryParse<Category>("esports", out _));
        Assert.Throws<FormatException>(() => DbEnum.Parse<SkipReason>(""));
    }

    [Fact]
    public void DbEnum_MatchesMigrationEnums()
    {
        Assert.Equal(["Game", "Mechanics", "Review", "Physical", "Recovery"], Enum.GetValues<Category>().Select(DbEnum.ToDb));
        Assert.Equal(["scheduled", "completed", "skipped", "missed"], Enum.GetValues<QuestStatus>().Select(DbEnum.ToDb));
        Assert.Equal(["sick", "school", "rest", "other"], Enum.GetValues<SkipReason>().Select(DbEnum.ToDb));
        Assert.Equal(["quest", "balance_bonus", "streak_bonus", "break"], Enum.GetValues<XpKind>().Select(DbEnum.ToDb));
        Assert.Equal(["athlete", "coach"], Enum.GetValues<UserRole>().Select(DbEnum.ToDb));
    }

    [Fact]
    public void DbEnum_ParsesCapitalizedCategory() => Assert.Equal(Category.Physical, DbEnum.Parse<Category>("Physical"));

    [Fact]
    public void DbEnum_RoundTripsAllValues()
    {
        foreach (var k in Enum.GetValues<XpKind>()) Assert.Equal(k, DbEnum.Parse<XpKind>(DbEnum.ToDb(k)));
        foreach (var c in Enum.GetValues<Category>()) Assert.Equal(c, DbEnum.Parse<Category>(DbEnum.ToDb(c)));
    }

    [Fact]
    public void Block_Helpers()
    {
        var b = new ScheduleBlock(Guid.NewGuid(), Guid.NewGuid(), "Ranked", Category.Game, 3, new TimeOnly(22, 30), 90);
        Assert.Equal(DayOfWeek.Wednesday, b.DayOfWeek());
        Assert.Equal(22 * 60 + 30, b.StartMinute());
        Assert.Equal(24 * 60, b.EndMinute());
        Assert.False(b.IsAssigned);
        Assert.True((b with { AssignedBy = Guid.NewGuid() }).IsAssigned);
    }

    [Fact]
    public void ScheduledQuest_FromInstance()
    {
        var block = new ScheduleBlock(Guid.NewGuid(), Guid.NewGuid(), "Aim", Category.Mechanics, 1, new TimeOnly(9, 0), 45);
        var start = new DateTimeOffset(2026, 11, 16, 15, 0, 0, TimeSpan.Zero);
        var qi = new QuestInstance(Guid.NewGuid(), block.Id, block.UserId, start, start.AddMinutes(45), QuestStatus.Completed);
        var sq = ScheduledQuest.From(qi, block);
        Assert.Equal(qi.Id, sq.QuestId);
        Assert.Equal("Aim", sq.Title);
        Assert.Equal(Category.Mechanics, sq.Category);
        Assert.Equal(QuestStatus.Completed, sq.Status);
        Assert.Equal(45, sq.DurationMin);
    }

    [Fact]
    public void ScheduledQuest_FromSnapshotWithDeletedBlock()
    {
        var start = new DateTimeOffset(2026, 11, 16, 15, 0, 0, TimeSpan.Zero);
        var qi = new QuestInstance(Guid.NewGuid(), null, Guid.NewGuid(), start, start.AddMinutes(30),
            Title: "Stretch", Category: Category.Physical, LocalDate: new DateOnly(2026, 11, 16));
        var sq = ScheduledQuest.From(qi);
        Assert.Equal(qi.Id, sq.BlockId);
        Assert.Equal(qi.Id, sq.QuestId);
        Assert.Equal("Stretch", sq.Title);
        Assert.Equal(Category.Physical, sq.Category);
        Assert.Equal(30, qi.DurationMin);
        Assert.Throws<ArgumentException>(() => ScheduledQuest.From(qi with { Title = null }));
    }

    [Fact]
    public void ScheduledQuest_FromBlockFallsBackToBlockIdWhenNull()
    {
        var block = new ScheduleBlock(Guid.NewGuid(), Guid.NewGuid(), "Aim", Category.Mechanics, 1, new TimeOnly(9, 0), 45);
        var start = new DateTimeOffset(2026, 11, 16, 15, 0, 0, TimeSpan.Zero);
        var qi = new QuestInstance(Guid.NewGuid(), null, block.UserId, start, start.AddMinutes(45));
        Assert.Equal(block.Id, ScheduledQuest.From(qi, block).BlockId);
    }

    [Fact]
    public void Streak_UsesStoredLocalDate()
    {
        // 03:00 UTC is the previous evening in Chicago, but the server's local_date wins.
        var start = new DateTimeOffset(2026, 11, 17, 3, 0, 0, TimeSpan.Zero);
        var qi = new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, start, start.AddHours(1), QuestStatus.Completed,
            LocalDate: new DateOnly(2026, 11, 17));
        var days = StreakCalculator.Summarize([qi], TimeZones.Find("America/Chicago"));
        Assert.Equal(new DateOnly(2026, 11, 17), Assert.Single(days).Date);
    }

    [Fact]
    public void Categories()
    {
        Assert.True(Category.Game.IsPlay());
        Assert.True(Category.Mechanics.IsPlay());
        Assert.False(Category.Review.IsPlay());
        Assert.True(Category.Review.CountsTowardScreenTime());
        Assert.False(Category.Physical.CountsTowardScreenTime());
        Assert.False(Category.Recovery.CountsTowardScreenTime());
    }

    [Fact]
    public void TimeZones_LocalIanaIdResolves() => Assert.NotNull(TimeZones.Find(TimeZones.LocalIanaId()));
}
