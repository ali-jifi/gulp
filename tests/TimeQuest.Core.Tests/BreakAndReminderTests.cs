using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class BreakSchedulerTests
{
    internal static readonly DateTimeOffset T0 = new(2026, 11, 16, 18, 0, 0, TimeSpan.Zero);

    internal static ScheduledQuest Q(int startMin, int durMin, Category cat = Category.Game, QuestStatus status = QuestStatus.Scheduled, Guid? blockId = null) =>
        new(blockId ?? Guid.NewGuid(), $"{cat} quest", cat, T0.AddMinutes(startMin), T0.AddMinutes(startMin + durMin), Guid.NewGuid(), status);

    private static IEnumerable<int> Starts(IEnumerable<BreakSlot> breaks) => breaks.Select(b => (int)(b.StartsAt - T0).TotalMinutes);

    [Fact]
    public void ExactlyOneIntervalHasNoBreak() => Assert.Empty(BreakScheduler.Schedule([Q(0, 60)]));

    [Fact]
    public void DefaultsGiveBreakEvery60For10()
    {
        var breaks = BreakScheduler.Schedule([Q(0, 150)]);
        Assert.Equal([60, 130], Starts(breaks));
        Assert.All(breaks, b => Assert.Equal(TimeSpan.FromMinutes(10), b.EndsAt - b.StartsAt));
    }

    [Fact]
    public void TwoHourBlockHasOneBreak() => Assert.Equal([60], Starts(BreakScheduler.Schedule([Q(0, 120)])));

    [Fact]
    public void BackToBackPlayIsContinuous()
    {
        var second = Q(60, 60, Category.Mechanics);
        var breaks = BreakScheduler.Schedule([second, Q(0, 60)]);
        Assert.Equal([60], Starts(breaks));
        Assert.Equal(second.BlockId, breaks[0].BlockId);
    }

    [Fact]
    public void OverlappingPlayMergesIntoOneSession() =>
        Assert.Equal([60, 130], Starts(BreakScheduler.Schedule([Q(0, 90), Q(45, 120)])));

    [Fact]
    public void GapResetsTheSession() => Assert.Empty(BreakScheduler.Schedule([Q(0, 60), Q(65, 60)]));

    [Fact]
    public void NonPlayCategoriesIgnoredAndDoNotBridge()
    {
        Assert.Empty(BreakScheduler.Schedule([Q(0, 240, Category.Review), Q(0, 240, Category.Physical), Q(0, 240, Category.Recovery)]));
        Assert.Empty(BreakScheduler.Schedule([Q(0, 50), Q(50, 30, Category.Review), Q(80, 50)]));
    }

    [Fact]
    public void SkippedAndMissedIgnoredCompletedKept()
    {
        Assert.Empty(BreakScheduler.Schedule([Q(0, 120, status: QuestStatus.Skipped), Q(0, 120, status: QuestStatus.Missed)]));
        Assert.Single(BreakScheduler.Schedule([Q(0, 120, status: QuestStatus.Completed)]));
    }

    [Fact]
    public void CustomIntervalAndLength()
    {
        var breaks = BreakScheduler.Schedule([Q(0, 90)], breakEveryMin: 30, breakLenMin: 5);
        Assert.Equal([30, 65], Starts(breaks));
        Assert.Equal(T0.AddMinutes(70), breaks[1].EndsAt);
    }

    [Theory]
    [InlineData(10, 30)]
    [InlineData(30, 30)]
    [InlineData(120, 120)]
    [InlineData(500, 120)]
    public void IntervalClampedTo30To120(int input, int expected)
    {
        Assert.Equal(expected, BreakScheduler.ClampBreakEvery(input));
        Assert.Equal(expected, (int)(BreakScheduler.Schedule([Q(0, 240)], input, 10)[0].StartsAt - T0).TotalMinutes);
    }

    [Fact]
    public void PromptsRotate()
    {
        var breaks = BreakScheduler.Schedule([Q(0, 200), Q(300, 200)], breakEveryMin: 30, breakLenMin: 5);
        Assert.True(breaks.Count >= 5);
        Assert.Equal(
            [BreakPromptKind.Stretch, BreakPromptKind.Hydrate, BreakPromptKind.EyeRest, BreakPromptKind.Walk, BreakPromptKind.Stretch],
            breaks.Take(5).Select(b => b.Prompt.Kind));
        Assert.All(BreakScheduler.Prompts, p => Assert.False(string.IsNullOrWhiteSpace(p.Text)));
        Assert.Equal(BreakPromptKind.Walk, BreakScheduler.PromptFor(-1).Kind);
    }

    [Fact]
    public void IdsAreStableAndUnique()
    {
        var quests = new[] { Q(0, 240), Q(300, 240) };
        var a = BreakScheduler.Schedule(quests);
        var b = BreakScheduler.Schedule(quests.Reverse());
        Assert.Equal(a.Select(x => x.Id), b.Select(x => x.Id));
        Assert.Equal(a.Count, a.Select(x => x.Id).Distinct().Count());
        Assert.Equal($"break:{T0.AddMinutes(60).ToUnixTimeSeconds()}", a[0].Id);
    }
}

public class ReminderPlannerTests
{
    private static readonly DateTimeOffset Now = BreakSchedulerTests.T0;
    private static ScheduledQuest Q(int startMin, int durMin, Category cat = Category.Game, QuestStatus status = QuestStatus.Scheduled) =>
        BreakSchedulerTests.Q(startMin, durMin, cat, status);

    [Fact]
    public void QuestReminderFiresLeadMinutesBefore()
    {
        var q = Q(60, 30, Category.Physical);
        var r = Assert.Single(ReminderPlanner.Plan([q], new ReminderSettings(LeadMin: 10), Now));
        Assert.Equal(ReminderKind.QuestStart, r.Kind);
        Assert.Equal(Now.AddMinutes(50), r.FireAt);
        Assert.Equal(q.Title, r.Title);
        Assert.Equal(q.QuestId, r.QuestId);
        Assert.Equal(q.BlockId, r.BlockId);
        Assert.Equal(q.StartsAt, r.EventStartsAt);
        Assert.Contains("10 min", r.Body);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(60, 60)]
    [InlineData(90, 60)]
    public void LeadClampedTo0To60(int lead, int expected)
    {
        var r = Assert.Single(ReminderPlanner.Plan([Q(120, 30, Category.Review)], new ReminderSettings(lead), Now));
        Assert.Equal(Now.AddMinutes(120 - expected), r.FireAt);
    }

    [Fact]
    public void Only48HourWindowAndFutureFireTimes()
    {
        var quests = new[]
        {
            Q(5, 30, Category.Physical),             // fire at -5: past
            Q(10, 30, Category.Physical),            // fire at 0: included
            Q(48 * 60 + 9, 30, Category.Physical),   // fire just before horizon
            Q(48 * 60 + 10, 30, Category.Physical),  // fire exactly at horizon: excluded
            Q(50 * 60, 30, Category.Physical),
        };
        var reminders = ReminderPlanner.Plan(quests, new ReminderSettings(), Now);
        Assert.Equal([Now, Now.AddMinutes(48 * 60 - 1)], reminders.Select(r => r.FireAt));
    }

    [Fact]
    public void NonScheduledQuestsGetNoStartReminder() =>
        Assert.Empty(ReminderPlanner.Plan(
            [Q(60, 30, Category.Physical, QuestStatus.Completed), Q(90, 30, Category.Physical, QuestStatus.Skipped)],
            new ReminderSettings(), Now));

    [Fact]
    public void IncludesBreaksForSessionInProgress()
    {
        // Session started 70 min ago: the +60 break is past, the +130 break is in 60 min.
        var reminders = ReminderPlanner.Plan([Q(-70, 180)], new ReminderSettings(), Now);
        var r = Assert.Single(reminders);
        Assert.Equal(ReminderKind.Break, r.Kind);
        Assert.Equal(Now.AddMinutes(60), r.FireAt);
        Assert.NotNull(r.Prompt);
        Assert.StartsWith("break:", r.Id);
    }

    [Fact]
    public void UsesProfileSettings()
    {
        var profile = new Profile(Guid.NewGuid(), "Ali", UserRole.Athlete, "America/Chicago", 1,
            BreakEveryMin: 30, BreakLenMin: 5, ReminderLeadMin: 15);
        var reminders = ReminderPlanner.Plan([Q(60, 60)], profile, Now);
        Assert.Equal([ReminderKind.QuestStart, ReminderKind.Break], reminders.Select(r => r.Kind));
        Assert.Equal([Now.AddMinutes(45), Now.AddMinutes(90)], reminders.Select(r => r.FireAt));
        Assert.Contains("5 min", reminders[1].Body);
    }

    [Fact]
    public void SortedByFireTimeAndIdsStableAcrossRebuilds()
    {
        var quests = new[] { Q(600, 120), Q(60, 150), Q(300, 30, Category.Physical) };
        var first = ReminderPlanner.Plan(quests, new ReminderSettings(), Now);
        Assert.Equal(first.OrderBy(r => r.FireAt), first);

        var later = ReminderPlanner.Plan(quests, new ReminderSettings(), Now.AddMinutes(30));
        Assert.Equal(first.Select(r => r.Id), later.Select(r => r.Id));
        Assert.Equal(first.Count, first.Select(r => r.Id).Distinct().Count());
        Assert.All(first, r => Assert.True(r.Id.Length <= 64));
    }

    [Fact]
    public void QuestIdIsBlockPlusStart()
    {
        var q = Q(60, 30);
        Assert.Equal($"quest:{q.BlockId:N}:{q.StartsAt.ToUnixTimeSeconds()}", ReminderPlanner.QuestReminderId(q.BlockId, q.StartsAt));
        // Generated (no QuestId) and stored versions of the same quest share the reminder id.
        var generated = q with { QuestId = null };
        Assert.Equal(
            ReminderPlanner.Plan([q], new ReminderSettings(), Now)[0].Id,
            ReminderPlanner.Plan([generated], new ReminderSettings(), Now)[0].Id);
    }

    [Fact]
    public void Snooze()
    {
        var r = ReminderPlanner.Plan([Q(60, 30)], new ReminderSettings(), Now)[0];
        var s = ReminderPlanner.Snooze(r, Now.AddMinutes(50));
        Assert.Equal(Now.AddMinutes(60), s.FireAt);
        Assert.NotEqual(r.Id, s.Id);
        Assert.Equal(r.QuestId, s.QuestId);
    }
}
