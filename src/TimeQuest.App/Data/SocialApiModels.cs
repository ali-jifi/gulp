using TimeQuest.Core.Models;

namespace TimeQuest.App.Data;

// team-hub, team-action, cosmetics and cosmetics-action shapes (.claude/social-contract.md). Enum-like fields stay strings
// (parsed with DbEnum where the UI needs them) so an unknown value from a newer server doesn't break deserialization.

/// <summary>Cosmetic art drawn in code: style + "#RRGGBB" colors (+ display text for titles).</summary>
public sealed record ItemArt(string Style, IReadOnlyList<string>? Colors = null, string? Text = null);

public sealed record EquippedItem(string Id, ItemArt? Art);

/// <summary>Player card used wherever a player is listed. JoinedAt is only set on team-hub members.</summary>
public sealed record PlayerCard(
    Guid UserId, string DisplayName, int AvatarBase, int Level,
    EquippedItem? Frame = null, EquippedItem? Banner = null, EquippedItem? Badge = null, EquippedItem? Title = null,
    string? SeasonTier = null, string? TeamRole = null, DateTimeOffset? JoinedAt = null)
{
    public TeamRole? Role => DbEnum.TryParse<TeamRole>(TeamRole, out var r) ? r : null;
    public SeasonTier? Tier => DbEnum.TryParse<SeasonTier>(SeasonTier, out var t) ? t : null;

    public EquippedItem? Slot(ItemSlot slot) => slot switch
    {
        ItemSlot.Frame => Frame,
        ItemSlot.Banner => Banner,
        ItemSlot.Badge => Badge,
        _ => Title,
    };

    public PlayerCard WithSlot(ItemSlot slot, EquippedItem? item) => slot switch
    {
        ItemSlot.Frame => this with { Frame = item },
        ItemSlot.Banner => this with { Banner = item },
        ItemSlot.Badge => this with { Badge = item },
        _ => this with { Title = item },
    };
}

/// <summary>Leaderboard row, team-challenge standing or podium place.</summary>
public sealed record RankRow(int Rank, PlayerCard Player, int Score, int? StreakDays = null);

public sealed record HubTeam(Guid Id, string Name, string? InviteCode);

public sealed record TeamGoal(string Kind, int Target, int Progress, DateTimeOffset? AchievedAt);

public sealed record Announcement(Guid Id, PlayerCard Author, string Body, DateTimeOffset CreatedAt, bool CanDelete);

public sealed record TeamChallengeInfo(string Kind, string Label, PlayerCard? SetBy, bool CanChange, IReadOnlyList<RankRow> Standings);

public sealed record H2HChallenge(
    Guid Id, PlayerCard Challenger, PlayerCard Opponent, string Metric, string Status, string WeekStart,
    int? ChallengerScore, int? OpponentScore, Guid? WinnerId, bool CanAccept, bool CanCancel);

public sealed record TeamHubResponse(
    HubTeam Team, string MyTeamRole, string WeekStart, IReadOnlyList<PlayerCard> Members, PlayerCard Owner, TeamGoal? Goal,
    IReadOnlyList<Announcement> Announcements, TeamChallengeInfo? TeamChallenge, IReadOnlyList<H2HChallenge> Challenges,
    IReadOnlyDictionary<string, IReadOnlyList<RankRow>> Leaderboards, IReadOnlyList<RankRow> LastWeekPodium, IReadOnlyList<string> Notices);

public sealed record TeamActionResponse(bool Ok, string? InviteCode = null, Announcement? Announcement = null, H2HChallenge? Challenge = null);

public sealed record EquippedIds(string? Frame, string? Banner, string? Badge, string? Title)
{
    public string? Get(ItemSlot slot) => slot switch
    {
        ItemSlot.Frame => Frame,
        ItemSlot.Banner => Banner,
        ItemSlot.Badge => Badge,
        _ => Title,
    };
}

public sealed record CatalogItem(
    string Id, string Slot, string Name, string Description, string Source, ItemArt Art, bool Owned,
    int? UnlockLevel, int? Price, string? AchievementId);

public sealed record AchievementProgress(int Current, int Target);

public sealed record AchievementInfo(
    string Id, string Name, string Description, int Coins, string? RewardItemId, DateTimeOffset? EarnedAt, AchievementProgress? Progress);

public sealed record SeasonInfo(string Id, int QualifyingDays, string Tier, string? NextTier, int? DaysToNext, string EndsOn);

public sealed record PastSeason(string Id, string Tier, int QualifyingDays);

public sealed record CosmeticsResponse(
    int Coins, EquippedIds Equipped, IReadOnlyList<CatalogItem> Items, IReadOnlyList<AchievementInfo> Achievements,
    SeasonInfo? Season, IReadOnlyList<PastSeason> PastSeasons, PlayerCard? Card, IReadOnlyList<string> Notices);

public sealed record CosmeticsActionResponse(bool Ok, int? Coins = null, EquippedIds? Equipped = null);
