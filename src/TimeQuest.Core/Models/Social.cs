namespace TimeQuest.Core.Models;

// Team, competition and cosmetics values (.claude/social-contract.md). Database/API values via DbEnum (snake_case).

/// <summary>Role on a team. Owner = teams.coach_id; the others are team_members.team_role.</summary>
public enum TeamRole { Member, Captain, Assistant, Owner }

public enum ItemSlot { Frame, Banner, Badge, Title }

public enum ItemSource { Level, Achievement, Shop, Season, Default }

public enum SeasonTier { Bronze, Silver, Gold, Platinum, Diamond }

/// <summary>Head-to-head challenge metric.</summary>
public enum ChallengeMetric { Xp, PhysicalMinutes, Completion }

public enum ChallengeStatus { Pending, Active, Declined, Cancelled, Expired, Completed }

public enum GoalKind { TeamXp, AvgCompletion }

/// <summary>Weekly team challenge catalog.</summary>
public enum TeamChallengeKind { BreakAcks, BalanceDays, PhysicalMinutes, Completion, PerfectDays, Streak }

/// <summary>Team leaderboard boards: weekly XP, completion %, or completed minutes of a category.</summary>
public enum BoardKind { Xp, Completion, Physical, Mechanics, Game, Review, Recovery }

public enum CoinEventKind { ChallengeWin, ChallengeTie, TeamGoal, TeamChallenge, Achievement, Season, Purchase }

/// <summary>coin_events row: grants are positive, purchases negative; (kind, ref) is unique per user.</summary>
public sealed record CoinEvent(CoinEventKind Kind, int Amount, string Ref);

public static class ChallengeStatusExtensions
{
    /// <summary>Pending and active challenges still count toward the per-pair and per-week limits.</summary>
    public static bool IsOpen(this ChallengeStatus s) => s is ChallengeStatus.Pending or ChallengeStatus.Active;
}
