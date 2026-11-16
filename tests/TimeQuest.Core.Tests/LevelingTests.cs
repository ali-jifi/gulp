using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class LevelingTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 100)]
    [InlineData(3, 300)]
    [InlineData(4, 600)]
    [InlineData(5, 1000)]
    [InlineData(6, 1500)]
    public void XpForLevel_MatchesSpec(int level, int xp) => Assert.Equal(xp, Leveling.XpForLevel(level));

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(299, 2)]
    [InlineData(300, 3)]
    [InlineData(599, 3)]
    [InlineData(600, 4)]
    [InlineData(1499, 5)]
    [InlineData(1500, 6)]
    [InlineData(4500, 10)]
    [InlineData(4499, 9)]
    public void LevelFor(int xp, int level) => Assert.Equal(level, Leveling.LevelFor(xp));

    [Fact]
    public void LevelFor_IsConsistentWithXpForLevel()
    {
        for (var n = 1; n <= 200; n++)
        {
            Assert.Equal(n, Leveling.LevelFor(Leveling.XpForLevel(n)));
            if (n > 1) Assert.Equal(n - 1, Leveling.LevelFor(Leveling.XpForLevel(n) - 1));
        }
    }

    [Fact]
    public void XpForLevel_RejectsZero() => Assert.Throws<ArgumentOutOfRangeException>(() => Leveling.XpForLevel(0));

    [Fact]
    public void Progress_MidLevel()
    {
        var p = Leveling.Progress(450);
        Assert.Equal(3, p.Level);
        Assert.Equal(300, p.LevelStartXp);
        Assert.Equal(600, p.NextLevelXp);
        Assert.Equal(150, p.XpIntoLevel);
        Assert.Equal(150, p.XpToNextLevel);
        Assert.Equal(300, p.XpSpanOfLevel);
        Assert.Equal(0.5, p.Progress);
    }

    [Fact]
    public void Progress_AtZeroAndExactThreshold()
    {
        var zero = Leveling.Progress(0);
        Assert.Equal(1, zero.Level);
        Assert.Equal(100, zero.XpToNextLevel);
        Assert.Equal(0, zero.Progress);

        var two = Leveling.Progress(100);
        Assert.Equal(2, two.Level);
        Assert.Equal(0, two.XpIntoLevel);
        Assert.Equal(200, two.XpToNextLevel);
    }

    [Theory]
    [InlineData(1, new CosmeticSlot[0])]
    [InlineData(2, new[] { CosmeticSlot.Frame })]
    [InlineData(3, new[] { CosmeticSlot.Frame })]
    [InlineData(4, new[] { CosmeticSlot.Frame, CosmeticSlot.Banner })]
    [InlineData(5, new[] { CosmeticSlot.Frame, CosmeticSlot.Banner })]
    [InlineData(6, new[] { CosmeticSlot.Frame, CosmeticSlot.Banner, CosmeticSlot.Badge })]
    [InlineData(12, new[] { CosmeticSlot.Frame, CosmeticSlot.Banner, CosmeticSlot.Badge })]
    public void UnlockedCosmetics(int level, CosmeticSlot[] expected) => Assert.Equal(expected, Leveling.UnlockedCosmetics(level));

    [Fact]
    public void CosmeticsUnlockAtSpecXp()
    {
        Assert.Contains(CosmeticSlot.Frame, Leveling.UnlockedCosmetics(Leveling.LevelFor(100)));
        Assert.Contains(CosmeticSlot.Banner, Leveling.UnlockedCosmetics(Leveling.LevelFor(600)));
        Assert.DoesNotContain(CosmeticSlot.Badge, Leveling.UnlockedCosmetics(Leveling.LevelFor(1499)));
        Assert.Contains(CosmeticSlot.Badge, Leveling.UnlockedCosmetics(Leveling.LevelFor(1500)));
    }

    [Fact]
    public void SixAvatars()
    {
        Assert.Equal(6, Leveling.Avatars.Count);
        Assert.Equal([1, 2, 3, 4, 5, 6], Leveling.Avatars.Select(a => a.Id));
        Assert.Equal(6, Leveling.Avatars.Select(a => a.Key).Distinct().Count());
        Assert.True(Leveling.IsValidAvatar(6));
        Assert.False(Leveling.IsValidAvatar(0));
        Assert.False(Leveling.IsValidAvatar(7));
    }
}
