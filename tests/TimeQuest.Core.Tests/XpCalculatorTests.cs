using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class XpCalculatorTests
{
    [Theory]
    [InlineData(Category.Physical, 30, 15)]
    [InlineData(Category.Mechanics, 30, 12)]
    [InlineData(Category.Review, 30, 12)]
    [InlineData(Category.Game, 30, 10)]
    [InlineData(Category.Game, 120, 40)]
    [InlineData(Category.Physical, 60, 30)]
    [InlineData(Category.Physical, 45, 23)] // 22.5 rounds half up
    [InlineData(Category.Mechanics, 15, 6)]
    [InlineData(Category.Game, 15, 5)]
    [InlineData(Category.Game, 20, 7)] // 6.67
    [InlineData(Category.Game, 240, 80)]
    [InlineData(Category.Game, 0, 0)]
    [InlineData(Category.Recovery, 15, 5)]
    [InlineData(Category.Recovery, 240, 5)]
    public void BaseQuestXp(Category category, int minutes, int expected) =>
        Assert.Equal(expected, XpCalculator.BaseQuestXp(category, minutes));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0)]
    [InlineData(7, 10)]
    [InlineData(13, 10)]
    [InlineData(14, 20)]
    [InlineData(21, 30)]
    [InlineData(28, 30)]
    [InlineData(100, 30)]
    [InlineData(-3, 0)]
    public void StreakBonusPercent_CappedAt30(int days, int pct) => Assert.Equal(pct, XpCalculator.StreakBonusPercent(days));

    [Fact]
    public void StreakBonusXp()
    {
        Assert.Equal(4, XpCalculator.StreakBonusXp(40, 7));
        Assert.Equal(12, XpCalculator.StreakBonusXp(40, 30));
        Assert.Equal(2, XpCalculator.StreakBonusXp(15, 7)); // 1.5 rounds up
        Assert.Equal(0, XpCalculator.StreakBonusXp(40, 6));
    }

    [Fact]
    public void BalanceBonus()
    {
        Assert.True(XpCalculator.EarnsBalanceBonus(Category.Physical, [Category.Game]));
        Assert.True(XpCalculator.EarnsBalanceBonus(Category.Mechanics, [Category.Physical]));
        Assert.False(XpCalculator.EarnsBalanceBonus(Category.Physical, [Category.Review]));
        Assert.False(XpCalculator.EarnsBalanceBonus(Category.Game, []));
        Assert.False(XpCalculator.EarnsBalanceBonus(Category.Physical, [Category.Game], alreadyAwardedToday: true));
    }

    [Theory]
    [InlineData(50, 0, 50)]
    [InlineData(50, 200, 50)]
    [InlineData(50, 220, 30)]
    [InlineData(50, 250, 0)]
    [InlineData(50, 300, 0)]
    [InlineData(300, 0, 250)]
    public void DailyCap(int amount, int earned, int expected) => Assert.Equal(expected, XpCalculator.ApplyDailyCap(amount, earned));

    [Fact]
    public void Preview_AllComponents()
    {
        var p = XpCalculator.Preview(Category.Physical, 60, streakDays: 14, xpEarnedToday: 40, earnsBalanceBonus: true);
        Assert.Equal(30, p.BaseXp);
        Assert.Equal(6, p.StreakBonusXp);
        Assert.Equal(20, p.BalanceBonusXp);
        Assert.Equal(56, p.Total);
        Assert.False(p.Capped);
    }

    [Fact]
    public void Preview_CappedAt250()
    {
        var p = XpCalculator.Preview(Category.Game, 240, streakDays: 21, xpEarnedToday: 200, earnsBalanceBonus: true);
        Assert.Equal(80 + 24 + 20, p.Uncapped);
        Assert.Equal(50, p.Total);
        Assert.True(p.Capped);
    }

    [Fact]
    public void Preview_ZeroWhenCapReached()
    {
        var p = XpCalculator.Preview(Category.Recovery, 30, 0, 250, false);
        Assert.Equal(0, p.Total);
        Assert.True(p.Capped);
    }
}
