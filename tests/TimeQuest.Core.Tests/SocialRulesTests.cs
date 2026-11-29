using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.Core.Tests;

public class SocialRulesTests
{
    [Theory]
    [InlineData(0, SeasonTier.Bronze)]
    [InlineData(7, SeasonTier.Bronze)]
    [InlineData(8, SeasonTier.Silver)]
    [InlineData(13, SeasonTier.Silver)]
    [InlineData(14, SeasonTier.Gold)]
    [InlineData(19, SeasonTier.Gold)]
    [InlineData(20, SeasonTier.Platinum)]
    [InlineData(25, SeasonTier.Platinum)]
    [InlineData(26, SeasonTier.Diamond)]
    [InlineData(31, SeasonTier.Diamond)]
    [InlineData(-3, SeasonTier.Bronze)]
    public void Season_TierFromQualifyingDays(int days, SeasonTier tier) => Assert.Equal(tier, SeasonRules.TierFor(days));

    [Theory]
    [InlineData(0, 8)]
    [InlineData(9, 5)]
    [InlineData(19, 1)]
    [InlineData(25, 1)]
    public void Season_DaysToNext(int days, int expected) => Assert.Equal(expected, SeasonRules.DaysToNext(days));

    [Fact]
    public void Season_DiamondHasNoNextTier()
    {
        Assert.Null(SeasonRules.NextTier(SeasonTier.Diamond));
        Assert.Null(SeasonRules.DaysToNext(30));
        Assert.Equal(1, SeasonRules.ProgressToNext(30));
        Assert.Equal(SeasonTier.Gold, SeasonRules.NextTier(SeasonTier.Silver));
    }

    [Fact]
    public void Season_ProgressWithinTier()
    {
        Assert.Equal(0, SeasonRules.ProgressToNext(8));
        Assert.Equal(0.5, SeasonRules.ProgressToNext(11));
        Assert.Equal(7 / 8.0, SeasonRules.ProgressToNext(7));
    }

    [Theory]
    [InlineData(SeasonTier.Bronze, 0)]
    [InlineData(SeasonTier.Silver, 25)]
    [InlineData(SeasonTier.Gold, 50)]
    [InlineData(SeasonTier.Platinum, 100)]
    [InlineData(SeasonTier.Diamond, 200)]
    public void Season_CoinRewards(SeasonTier tier, int coins) => Assert.Equal(coins, SeasonRules.CoinReward(tier));

    [Fact]
    public void Season_IdsFramesAndEnd()
    {
        Assert.Equal("2026-02", SeasonRules.SeasonId(new DateOnly(2026, 2, 14)));
        Assert.Equal(new DateOnly(2028, 2, 29), SeasonRules.EndsOn(new DateOnly(2028, 2, 3)));
        Assert.Equal("season_platinum", SeasonRules.FrameItemId(SeasonTier.Platinum));
    }

    [Fact]
    public void Season_CountsOnlyQualifyingDaysOfTheMonth()
    {
        var days = new[]
        {
            new DayOutcome(new DateOnly(2026, 10, 31), 2, 2), // previous month
            new DayOutcome(new DateOnly(2026, 11, 1), 10, 7), // 70%: counts
            new DayOutcome(new DateOnly(2026, 11, 2), 10, 6), // 60%: no
            new DayOutcome(new DateOnly(2026, 11, 3), 0, 0), // no quests
            new DayOutcome(new DateOnly(2026, 11, 4), 1, 1),
        };
        Assert.Equal(2, SeasonRules.QualifyingDays(days, "2026-11"));
    }

    [Fact]
    public void Coins_BalanceFromXpAndEvents()
    {
        Assert.Equal(0, CoinRules.Balance(9, []));
        Assert.Equal(123, CoinRules.Balance(1239, []));
        var events = new[]
        {
            new CoinEvent(CoinEventKind.ChallengeWin, 40, "c1"),
            new CoinEvent(CoinEventKind.Season, 50, "2026-10"),
            new CoinEvent(CoinEventKind.Purchase, -150, "frame_gem"),
        };
        Assert.Equal(63, CoinRules.Balance(1239, events));
    }

    [Fact]
    public void Coins_AffordAndChallengeRewards()
    {
        Assert.True(CoinRules.CanAfford(150, 150));
        Assert.False(CoinRules.CanAfford(149, 150));
        Assert.Equal(40, CoinRules.ChallengeReward(120, 95));
        Assert.Equal(0, CoinRules.ChallengeReward(95, 120));
        Assert.Equal(15, CoinRules.ChallengeReward(80, 80));
    }

    [Theory]
    [InlineData(TeamRole.Owner, TeamPermission.RemoveMember, true)]
    [InlineData(TeamRole.Assistant, TeamPermission.RemoveMember, false)]
    [InlineData(TeamRole.Owner, TeamPermission.RegenerateInviteCode, true)]
    [InlineData(TeamRole.Assistant, TeamPermission.SetTeamRoles, false)]
    [InlineData(TeamRole.Assistant, TeamPermission.ViewCompletionGrid, true)]
    [InlineData(TeamRole.Assistant, TeamPermission.AssignTemplates, true)]
    [InlineData(TeamRole.Assistant, TeamPermission.SetGoal, true)]
    [InlineData(TeamRole.Captain, TeamPermission.SetGoal, false)]
    [InlineData(TeamRole.Captain, TeamPermission.PostAnnouncement, true)]
    [InlineData(TeamRole.Captain, TeamPermission.SetTeamChallenge, true)]
    [InlineData(TeamRole.Captain, TeamPermission.ViewCompletionGrid, false)]
    [InlineData(TeamRole.Member, TeamPermission.PostAnnouncement, false)]
    [InlineData(TeamRole.Member, TeamPermission.SetTeamChallenge, false)]
    [InlineData(TeamRole.Member, TeamPermission.Leave, true)]
    [InlineData(TeamRole.Owner, TeamPermission.Leave, false)]
    public void Team_Permissions(TeamRole role, TeamPermission permission, bool allowed) =>
        Assert.Equal(allowed, TeamPermissions.Can(role, permission));

    [Fact]
    public void Team_AnnouncementDelete()
    {
        Assert.True(TeamPermissions.CanDeleteAnnouncement(TeamRole.Captain, isAuthor: true));
        Assert.False(TeamPermissions.CanDeleteAnnouncement(TeamRole.Captain, isAuthor: false));
        Assert.True(TeamPermissions.CanDeleteAnnouncement(TeamRole.Assistant, isAuthor: false));
        Assert.True(TeamPermissions.CanDeleteAnnouncement(TeamRole.Owner, isAuthor: false));
    }

    [Fact]
    public void Validation_Announcement()
    {
        Assert.NotNull(SocialValidation.Announcement(null));
        Assert.NotNull(SocialValidation.Announcement("   "));
        Assert.Null(SocialValidation.Announcement("Scrims at 7"));
        Assert.Null(SocialValidation.Announcement(new string('a', 280)));
        Assert.NotNull(SocialValidation.Announcement(new string('a', 281)));
    }

    [Theory]
    [InlineData(GoalKind.TeamXp, 99, false)]
    [InlineData(GoalKind.TeamXp, 100, true)]
    [InlineData(GoalKind.TeamXp, 100_000, true)]
    [InlineData(GoalKind.TeamXp, 100_001, false)]
    [InlineData(GoalKind.AvgCompletion, 9, false)]
    [InlineData(GoalKind.AvgCompletion, 10, true)]
    [InlineData(GoalKind.AvgCompletion, 100, true)]
    [InlineData(GoalKind.AvgCompletion, 101, false)]
    public void Validation_GoalTarget(GoalKind kind, int target, bool valid) =>
        Assert.Equal(valid, SocialValidation.GoalTarget(kind, target) is null);

    [Fact]
    public void Validation_TitleAndChallengeWindow()
    {
        Assert.Null(SocialValidation.Title("Grinder"));
        Assert.NotNull(SocialValidation.Title(""));
        Assert.NotNull(SocialValidation.Title(new string('x', 25)));
        var monday = new DateOnly(2026, 11, 16);
        Assert.True(SocialValidation.CanChangeTeamChallenge(monday, monday));
        Assert.True(SocialValidation.CanChangeTeamChallenge(monday.AddDays(1), monday));
        Assert.False(SocialValidation.CanChangeTeamChallenge(monday.AddDays(2), monday));
    }

    [Theory]
    [InlineData(TeamRole.Assistant, "assistant")]
    [InlineData(ChallengeMetric.PhysicalMinutes, "physical_minutes")]
    [InlineData(GoalKind.AvgCompletion, "avg_completion")]
    [InlineData(TeamChallengeKind.BreakAcks, "break_acks")]
    [InlineData(CoinEventKind.ChallengeTie, "challenge_tie")]
    [InlineData(ItemSlot.Title, "title")]
    public void DbEnum_SocialValues(object value, string db)
    {
        var text = value switch
        {
            TeamRole v => DbEnum.ToDb(v),
            ChallengeMetric v => DbEnum.ToDb(v),
            GoalKind v => DbEnum.ToDb(v),
            TeamChallengeKind v => DbEnum.ToDb(v),
            CoinEventKind v => DbEnum.ToDb(v),
            ItemSlot v => DbEnum.ToDb(v),
            _ => throw new ArgumentException(null, nameof(value)),
        };
        Assert.Equal(db, text);
        Assert.True(DbEnum.TryParse<ChallengeStatus>("expired", out var s) && s == ChallengeStatus.Expired);
        Assert.True(ChallengeStatus.Active.IsOpen());
        Assert.False(ChallengeStatus.Completed.IsOpen());
    }
}
