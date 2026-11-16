using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class StreakCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 11, 15);
    private static DayOutcome Day(int daysAgo, int total, int completed) => new(Today.AddDays(-daysAgo), total, completed);

    [Theory]
    [InlineData(10, 7, true)]
    [InlineData(10, 6, false)]
    [InlineData(3, 2, false)] // 66.7%
    [InlineData(3, 3, true)]
    [InlineData(4, 3, true)] // 75%
    [InlineData(0, 0, false)]
    public void DayCountsAt70Percent(int total, int completed, bool counts) => Assert.Equal(counts, new DayOutcome(Today, total, completed).Counts);

    [Fact]
    public void ConsecutiveDays() =>
        Assert.Equal(3, StreakCalculator.CurrentStreak([Day(0, 2, 2), Day(1, 3, 3), Day(2, 1, 1), Day(3, 2, 0), Day(4, 1, 1)], Today));

    [Fact]
    public void EmptyDaysNeitherCountNorBreak() =>
        Assert.Equal(3, StreakCalculator.CurrentStreak([Day(1, 1, 1), Day(2, 0, 0), Day(4, 2, 2), Day(6, 1, 1), Day(7, 4, 1)], Today));

    [Fact]
    public void TodayInProgressDoesNotBreak() =>
        Assert.Equal(2, StreakCalculator.CurrentStreak([Day(0, 4, 1), Day(1, 1, 1), Day(2, 1, 1)], Today));

    [Fact]
    public void FailedYesterdayBreaks() =>
        Assert.Equal(1, StreakCalculator.CurrentStreak([Day(0, 1, 1), Day(1, 3, 1), Day(2, 1, 1)], Today));

    [Fact]
    public void FutureDaysIgnoredAndEmptyInputIsZero()
    {
        Assert.Equal(0, StreakCalculator.CurrentStreak([], Today));
        Assert.Equal(1, StreakCalculator.CurrentStreak([Day(-1, 1, 0), Day(0, 1, 1)], Today));
    }

    [Fact]
    public void SkippedCountsAgainst()
    {
        var tz = TimeZones.Find("America/Chicago");
        var now = new DateTimeOffset(2026, 11, 15, 23, 0, 0, TimeSpan.FromHours(-6));
        QuestInstance Q(int daysAgo, int hour, QuestStatus s)
        {
            var start = TimeZones.ToUtc(Today.AddDays(-daysAgo), new TimeOnly(hour, 0), tz);
            return new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, start, start.AddHours(1), s);
        }

        var quests = new[]
        {
            Q(1, 10, QuestStatus.Completed), Q(1, 12, QuestStatus.Completed), Q(1, 14, QuestStatus.Skipped), // 66% -> breaks
            Q(2, 10, QuestStatus.Completed),
        };
        Assert.Equal(0, StreakCalculator.CurrentStreak(quests, tz, now));

        var withoutSkip = quests.Where(q => q.Status != QuestStatus.Skipped);
        Assert.Equal(2, StreakCalculator.CurrentStreak(withoutSkip, tz, now));
    }

    [Fact]
    public void Summarize_GroupsByLocalDate()
    {
        var tz = TimeZones.Find("America/Chicago");
        // 23:30 local on Nov 14 is 05:30 UTC Nov 15: must group under Nov 14.
        var late = new DateTimeOffset(2026, 11, 15, 5, 30, 0, TimeSpan.Zero);
        var days = StreakCalculator.Summarize(
        [
            new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, late, late.AddMinutes(30), QuestStatus.Completed),
            new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, late.AddHours(10), late.AddHours(11), QuestStatus.Missed),
        ], tz);
        Assert.Equal([new DayOutcome(new(2026, 11, 14), 1, 1), new DayOutcome(new(2026, 11, 15), 1, 0)], days);
    }
}

public class CompletionWindowTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 15, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddMinutes(60);

    [Theory]
    [InlineData(-10, false, CompletionDenialReason.TooEarly)]
    [InlineData(29, false, CompletionDenialReason.TooEarly)]
    [InlineData(30, true, CompletionDenialReason.None)]
    [InlineData(60, true, CompletionDenialReason.None)]
    [InlineData(60 + 360, true, CompletionDenialReason.None)]
    [InlineData(60 + 361, false, CompletionDenialReason.TooLate)]
    public void Window(int minutesAfterStart, bool can, CompletionDenialReason reason)
    {
        var check = CompletionWindow.Check(Start, End, Start.AddMinutes(minutesAfterStart));
        Assert.Equal(can, check.CanComplete);
        Assert.Equal(reason, check.Reason);
        Assert.Equal(Start.AddMinutes(30), check.OpensAt);
        Assert.Equal(End.AddHours(6), check.ClosesAt);
    }

    [Fact]
    public void OddDurationHalfway() =>
        Assert.Equal(Start.AddMinutes(22.5), CompletionWindow.OpensAt(Start, Start.AddMinutes(45)));

    [Theory]
    [InlineData(QuestStatus.Completed)]
    [InlineData(QuestStatus.Skipped)]
    [InlineData(QuestStatus.Missed)]
    public void NonScheduledQuestCannotComplete(QuestStatus status)
    {
        var q = new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, End, status);
        var check = CompletionWindow.Check(q, Start.AddMinutes(45));
        Assert.False(check.CanComplete);
        Assert.Equal(CompletionDenialReason.NotScheduled, check.Reason);
    }

    [Fact]
    public void ScheduledQuestInsideWindow() =>
        Assert.True(CompletionWindow.Check(new QuestInstance(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, End), Start.AddMinutes(45)).CanComplete);
}
