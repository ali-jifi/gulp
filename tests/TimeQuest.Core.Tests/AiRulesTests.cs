using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class AnswersValidatorTests
{
    private static OnboardingAnswers Valid() => AnswerOptions.Defaults() with { MainGame = "Valorant", Role = "Duelist", Goal = "Reach Immortal" };

    [Fact]
    public void DefaultsWithTextAreValid() => Assert.Empty(AnswersValidator.Validate(Valid()));

    [Fact]
    public void RequiresText()
    {
        var errors = AnswersValidator.Validate(AnswerOptions.Defaults());
        Assert.Contains(errors, e => e.Contains("main game"));
        Assert.Contains(errors, e => e.Contains("role"));
        Assert.Contains(errors, e => e.Contains("goal"));
    }

    [Theory]
    [InlineData("09:00", "15:00", true)]
    [InlineData("20:00", "24:00", true)]
    [InlineData("15:00", "09:00", false)]
    [InlineData("09:00", "09:00", false)]
    [InlineData("9:00", "15:00", false)]
    [InlineData("24:00", "24:00", false)]
    public void BusyWindows(string start, string end, bool ok)
    {
        var errors = AnswersValidator.Validate(Valid() with { BusyWindows = [new BusyWindow(1, start, end)] });
        Assert.Equal(ok, errors.Count == 0);
    }

    [Fact]
    public void RejectsBadMinutesAndSleep()
    {
        Assert.NotEmpty(AnswersValidator.Validate(Valid() with { AvailableMinutesPerDay = [60, 60, 60] }));
        Assert.NotEmpty(AnswersValidator.Validate(Valid() with { AvailableMinutesPerDay = [0, 0, 0, 0, 0, 0, 0] }));
        Assert.NotEmpty(AnswersValidator.Validate(Valid() with { AvailableMinutesPerDay = [1441, 0, 0, 0, 0, 0, 0] }));
        Assert.NotEmpty(AnswersValidator.Validate(Valid() with { Sleep = new SleepWindow("23:00", "23:00") }));
        Assert.NotEmpty(AnswersValidator.Validate(Valid() with { UpcomingEventDate = "12/05/2026" }));
        Assert.Empty(AnswersValidator.Validate(Valid() with { UpcomingEventDate = "2026-12-05" }));
    }

    [Fact]
    public void NormalizeDropsNoneWhenCombined()
    {
        var n = AnswersValidator.Normalize(Valid() with { ProblemAreas = ["none", "wrists", "wrists"], MainGame = "  CS2 " });
        Assert.Equal(new[] { "wrists" }, n.ProblemAreas);
        Assert.Equal("CS2", n.MainGame);
        Assert.Equal(new[] { "none" }, AnswersValidator.Normalize(Valid()).ProblemAreas);
    }

    [Theory]
    [InlineData("07:30", 450)]
    [InlineData("07:30:00", 450)]
    [InlineData("23:59", 1439)]
    [InlineData("24:00", null)]
    [InlineData("12:60", null)]
    [InlineData("noon", null)]
    public void ParsesHm(string s, int? minutes) => Assert.Equal(minutes, AnswersValidator.ParseHm(s));
}

public class PromptScheduleTests
{
    private static readonly DateOnly Wed = new(2026, 11, 18);

    [Fact]
    public void SleepOncePerDay()
    {
        Assert.True(PromptSchedule.ShouldPromptSleep(Wed, null));
        Assert.True(PromptSchedule.ShouldPromptSleep(Wed, Wed.AddDays(-1)));
        Assert.False(PromptSchedule.ShouldPromptSleep(Wed, Wed));
    }

    [Fact]
    public void CheckinOncePerWeek()
    {
        Assert.True(PromptSchedule.ShouldPromptCheckin(Wed, null));
        Assert.False(PromptSchedule.ShouldPromptCheckin(Wed, new DateOnly(2026, 11, 16))); // prompted Monday
        Assert.False(PromptSchedule.ShouldPromptCheckin(new DateOnly(2026, 11, 22), Wed)); // Sunday, same week
        Assert.True(PromptSchedule.ShouldPromptCheckin(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 22))); // next Monday
        Assert.True(PromptSchedule.ShouldPromptCheckin(new DateOnly(2026, 11, 26), new DateOnly(2026, 11, 16))); // first open Thursday
    }

    [Fact]
    public void CheckinCoversTheWeekThatEnded()
    {
        Assert.Equal(new DateOnly(2026, 11, 9), PromptSchedule.CheckinWeekFor(Wed));
        Assert.Equal(new DateOnly(2026, 11, 9), PromptSchedule.CheckinWeekFor(new DateOnly(2026, 11, 16)));
    }
}

public class SleepMathTests
{
    private static readonly TimeZoneInfo Chicago = TimeZones.Find("America/Chicago");

    [Fact]
    public void BedBeforeMidnightIsPreviousEvening()
    {
        var s = SleepMath.ToInstants(new DateOnly(2026, 11, 18), new TimeOnly(23, 30), new TimeOnly(7, 30), Chicago)!;
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 5, 30, 0, TimeSpan.Zero), s.BedAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 13, 30, 0, TimeSpan.Zero), s.WakeAt);
        Assert.Equal(TimeSpan.FromHours(8), s.Duration);
    }

    [Fact]
    public void BedAfterMidnightIsSameDay()
    {
        var s = SleepMath.ToInstants(new DateOnly(2026, 11, 18), new TimeOnly(1, 0), new TimeOnly(9, 15), Chicago)!;
        Assert.Equal(TimeSpan.FromMinutes(8 * 60 + 15), s.Duration);
    }

    [Fact]
    public void RejectsOverSixteenHours() =>
        Assert.Null(SleepMath.ToInstants(new DateOnly(2026, 11, 18), new TimeOnly(14, 0), new TimeOnly(13, 0), Chicago));
}

public class ProposalMatcherTests
{
    private static ScheduleBlock Block(string title, int wd, int h, int m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), title, Category.Game, wd, new TimeOnly(h, m), 60);

    private static readonly IReadOnlyList<ProposedBlock> Proposed =
    [
        new("Ranked queue", "Game", 1, "18:00", 90, "Evening is your preferred time.", ["deliberate_practice"]),
        new("Morning walk", "Physical", 2, "07:00", 30, "Builds toward 150 min/week.", ["who_aerobic"]),
    ];

    [Fact]
    public void MatchesInitialByTitleWeekdayAndStart()
    {
        var r = ProposalMatcher.Find(Block("ranked queue ", 1, 18, 0), Proposed);
        Assert.Equal("Evening is your preferred time.", r!.Text);
        Assert.Equal(new[] { "deliberate_practice" }, r.GuidelineIds);
        Assert.Null(ProposalMatcher.Find(Block("Ranked queue", 1, 18, 15), Proposed));
        Assert.Null(ProposalMatcher.Find(Block("Ranked queue", 2, 18, 0), Proposed));
        Assert.Null(ProposalMatcher.Find(Block("Duo queue", 1, 18, 0), Proposed));
    }

    [Fact]
    public void AdaptiveUsesAcceptedChangeReason()
    {
        var after = new ChangeBlock("Ranked queue", "Game", 1, "19:00", 60);
        IReadOnlyList<ProposalChange> changes =
        [
            new("remove", Guid.NewGuid(), new ChangeBlock("Late scrim", "Game", 3, "22:00", 60), null, "Too close to bed."),
            new("modify", Guid.NewGuid(), new ChangeBlock("Ranked queue", "Game", 1, "18:00", 90), after, "Shorter, later session.", ["spaced_practice"]),
        ];
        var block = Block("Ranked queue", 1, 19, 0);
        Assert.Equal("Shorter, later session.", ProposalMatcher.Find(block, [], changes)!.Text);
        Assert.Equal("Shorter, later session.", ProposalMatcher.Find(block, [], changes, [1])!.Text);
        Assert.Null(ProposalMatcher.Find(block, [], changes, [0]));
    }
}

public class ReviewMathTests
{
    [Theory]
    [InlineData(5.0, true, Trend.Better)]
    [InlineData(-5.0, true, Trend.Worse)]
    [InlineData(1.0, false, Trend.Worse)]
    [InlineData(-1.0, false, Trend.Better)]
    [InlineData(0.0, true, Trend.Same)]
    public void Trends(double delta, bool higherIsBetter, Trend expected) => Assert.Equal(expected, ReviewMath.TrendOf(delta, higherIsBetter));

    [Fact]
    public void NoTrendWithoutPreviousWeek() => Assert.Equal(Trend.None, ReviewMath.TrendOf(null));

    [Fact]
    public void Formats()
    {
        Assert.Equal("▲ 6 pts", ReviewMath.DeltaText(6, "pts"));
        Assert.Equal("▼ 0.6", ReviewMath.DeltaText(-0.6));
        Assert.Equal("= 0", ReviewMath.DeltaText(0));
        Assert.Equal("", ReviewMath.DeltaText(null));
        Assert.Equal("6 h 43 m", ReviewMath.Duration(402.5));
        Assert.Equal("45 m", ReviewMath.Duration(45));
        Assert.Equal("-", ReviewMath.Duration(null));
    }
}
