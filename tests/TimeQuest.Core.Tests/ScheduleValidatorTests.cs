using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class ScheduleValidatorTests
{
    private static ScheduleBlock B(int weekday, int h, int m, int dur, Category cat = Category.Game, bool active = true) =>
        new(Guid.NewGuid(), Guid.Empty, "b", cat, weekday, new TimeOnly(h, m), dur, Active: active);

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    [InlineData(240, true)]
    [InlineData(241, false)]
    public void DurationRange(int dur, bool ok) =>
        Assert.Equal(ok, !ScheduleValidator.ValidateBlock(B(1, 9, 0, dur)).Contains(BlockError.DurationOutOfRange));

    [Fact]
    public void BlockMayEndExactlyAtMidnight()
    {
        Assert.Empty(ScheduleValidator.ValidateBlock(B(1, 23, 0, 60)));
        Assert.Equal([BlockError.EndsAfterMidnight], ScheduleValidator.ValidateBlock(B(1, 23, 0, 61)));
    }

    [Fact]
    public void InvalidWeekday() =>
        Assert.Equal([BlockError.InvalidWeekday], ScheduleValidator.ValidateBlock(B(0, 9, 0, 60)));

    [Fact]
    public void MultipleErrors() =>
        Assert.Equal([BlockError.InvalidWeekday, BlockError.DurationOutOfRange, BlockError.EndsAfterMidnight],
            ScheduleValidator.ValidateBlock(B(8, 22, 0, 300)));

    [Fact]
    public void FindsOverlapsButNotTouching()
    {
        var a = B(1, 10, 0, 60);
        var b = B(1, 10, 30, 60);
        var c = B(1, 11, 0, 60);
        var otherDay = B(2, 10, 0, 60);
        var overlaps = ScheduleValidator.FindOverlaps([c, otherDay, b, a]);
        Assert.Equal(2, overlaps.Count);
        Assert.Equal((a.Id, b.Id), (overlaps[0].First.Id, overlaps[0].Second.Id));
        Assert.Equal((b.Id, c.Id), (overlaps[1].First.Id, overlaps[1].Second.Id));
    }

    [Fact]
    public void NestedBlocksOverlap()
    {
        var outer = B(4, 10, 0, 240);
        var overlaps = ScheduleValidator.FindOverlaps([outer, B(4, 11, 0, 60), B(4, 13, 0, 30)]);
        Assert.Equal(2, overlaps.Count);
        Assert.All(overlaps, o => Assert.Same(outer, o.First));
    }

    [Fact]
    public void InactiveBlocksIgnored() => Assert.Empty(ScheduleValidator.FindOverlaps([B(1, 10, 0, 60), B(1, 10, 0, 60, active: false)]));

    [Fact]
    public void OverlapsWithForDragging()
    {
        var dragged = B(1, 10, 0, 60);
        var hit = B(1, 10, 45, 30);
        var others = new IBlock[] { dragged, hit, B(1, 11, 0, 30), B(2, 10, 0, 60) };
        Assert.Equal([hit], ScheduleValidator.OverlapsWith(dragged, others));
    }

    [Fact]
    public void ScreenTimeCountsGameMechanicsReviewOnly()
    {
        var blocks = new[]
        {
            B(1, 8, 0, 240), B(1, 13, 0, 120, Category.Review), B(1, 16, 0, 60, Category.Mechanics),
            B(1, 18, 0, 120, Category.Physical), B(1, 21, 0, 60, Category.Recovery), B(1, 22, 0, 60, active: false),
            B(3, 10, 0, 60),
        };
        var minutes = ScheduleValidator.ScreenMinutesByWeekday(blocks);
        Assert.Equal(420, minutes[1]);
        Assert.Equal(60, minutes[3]);
        Assert.Equal(0, minutes[7]);

        var warning = Assert.Single(ScheduleValidator.CheckScreenTime(blocks, 400));
        Assert.Equal(new ScreenTimeWarning(1, 420, 400), warning);
        Assert.Equal(20, warning.OverByMin);
        Assert.Empty(ScheduleValidator.CheckScreenTime(blocks, 420));
        Assert.Empty(ScheduleValidator.CheckScreenTime(blocks, 0));
    }

    [Fact]
    public void WorksOnTemplateBlocks()
    {
        var t = Guid.NewGuid();
        var blocks = new IBlock[]
        {
            new TemplateBlock(Guid.NewGuid(), t, "Scrims", Category.Game, 5, new TimeOnly(18, 0), 120),
            new TemplateBlock(Guid.NewGuid(), t, "VOD", Category.Review, 5, new TimeOnly(19, 0), 60),
        };
        var result = ScheduleValidator.Validate(blocks, 120);
        Assert.True(result.IsValid);
        Assert.True(result.HasWarnings);
        Assert.Single(result.Overlaps);
        Assert.Equal(5, Assert.Single(result.ScreenTimeWarnings).Weekday);
    }

    [Fact]
    public void ValidateAggregates()
    {
        var bad = B(2, 23, 30, 60);
        var profile = new Profile(Guid.NewGuid(), "x", UserRole.Athlete, "UTC", 1, DailyScreenCapMin: 600);
        var result = ScheduleValidator.Validate([bad, B(1, 9, 0, 60)], profile);
        Assert.False(result.IsValid);
        Assert.Equal([BlockError.EndsAfterMidnight], result.InvalidBlocks[bad.Id]);
        Assert.False(result.HasWarnings);
    }
}
