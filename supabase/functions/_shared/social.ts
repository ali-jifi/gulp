// Pure team/competition rules (spec: .claude/social-contract.md). No I/O; unit-tested in social_test.ts.
import { addDays } from "./dates.ts";
import { type Category, computeStreak, type DayStat } from "./xp.ts";

export type TeamRole = "owner" | "assistant" | "captain" | "member";
export type MemberRole = Exclude<TeamRole, "owner">;
export const MEMBER_ROLES: MemberRole[] = ["member", "captain", "assistant"];

export type TeamPermission =
  | "manage_roster" // remove members, regenerate invite code, set team roles
  | "manage_plan" // completion grid, assign templates, edit assigned blocks
  | "set_goal"
  | "post_announcement"
  | "moderate_announcements"
  | "set_team_challenge";

const PERMISSIONS: Record<TeamPermission, TeamRole[]> = {
  manage_roster: ["owner"],
  manage_plan: ["owner", "assistant"],
  set_goal: ["owner", "assistant"],
  post_announcement: ["owner", "assistant", "captain"],
  moderate_announcements: ["owner", "assistant"],
  set_team_challenge: ["owner", "assistant", "captain"],
};

export function teamCan(role: TeamRole | null | undefined, permission: TeamPermission): boolean {
  return !!role && PERMISSIONS[permission].includes(role);
}

export function canDeleteAnnouncement(role: TeamRole, callerId: string, authorId: string): boolean {
  return callerId === authorId || teamCan(role, "moderate_announcements");
}

// Weeks ---------------------------------------------------------------------------------------------

// A week is over everywhere once Monday 00:00 has passed in UTC-12, plus the 6 h completion grace.
export const SETTLE_AFTER_WEEK_MS = (12 + 6) * 60 * 60 * 1000;

export function weekEndedForAll(weekStart: string, now: Date): boolean {
  return now.getTime() >= Date.parse(`${addDays(weekStart, 7)}T00:00:00Z`) + SETTLE_AFTER_WEEK_MS;
}

// Owner/assistant/captain may change the team challenge until Wednesday 00:00 (owner's local date).
export function teamChallengeChangeable(weekStart: string, ownerToday: string): boolean {
  return ownerToday >= weekStart && ownerToday < addDays(weekStart, 2);
}

// Metrics ------------------------------------------------------------------------------------------

export interface WeekQuest {
  category: Category;
  status: "scheduled" | "completed" | "skipped" | "missed";
  local_date: string;
  starts_at: string;
  ends_at: string;
}

export interface WeekXpEvent {
  kind: "quest" | "balance_bonus" | "streak_bonus" | "break";
  amount: number;
}

export interface WeekMetrics {
  xp: number;
  completion: number | null; // integer 0..100, null without quests
  minutes: Record<Category, number>; // completed minutes per category
  break_acks: number;
  balance_days: number;
  perfect_days: number;
  streak: number; // at week end (or today while the week runs)
}

export function pct(part: number, total: number): number | null {
  return total === 0 ? null : Math.round((part / total) * 100);
}

export function weekMetrics(
  weekStart: string,
  quests: WeekQuest[],
  xp: WeekXpEvent[],
  days: DayStat[],
  today: string,
): WeekMetrics {
  const minutes: Record<Category, number> = { Game: 0, Mechanics: 0, Review: 0, Physical: 0, Recovery: 0 };
  const byDay = new Map<string, { total: number; completed: number }>();
  let completed = 0;
  for (const q of quests) {
    const d = byDay.get(q.local_date) ?? { total: 0, completed: 0 };
    d.total++;
    if (q.status === "completed") {
      d.completed++;
      completed++;
      minutes[q.category] += Math.round((Date.parse(q.ends_at) - Date.parse(q.starts_at)) / 60000);
    }
    byDay.set(q.local_date, d);
  }
  const weekEnd = addDays(weekStart, 6);
  return {
    xp: xp.reduce((s, e) => s + e.amount, 0),
    completion: pct(completed, quests.length),
    minutes,
    break_acks: xp.filter((e) => e.kind === "break").length,
    balance_days: xp.filter((e) => e.kind === "balance_bonus").length,
    perfect_days: [...byDay.values()].filter((d) => d.total > 0 && d.completed === d.total).length,
    streak: computeStreak(days, today < weekEnd ? today : weekEnd),
  };
}

export type BoardId = "xp" | "completion" | "physical" | "mechanics" | "game" | "review" | "recovery";
export const BOARDS: BoardId[] = ["xp", "completion", "physical", "mechanics", "game", "review", "recovery"];

export function boardScore(board: BoardId, m: WeekMetrics): number {
  switch (board) {
    case "xp":
      return m.xp;
    case "completion":
      return m.completion ?? 0;
    case "physical":
      return m.minutes.Physical;
    case "mechanics":
      return m.minutes.Mechanics;
    case "game":
      return m.minutes.Game;
    case "review":
      return m.minutes.Review;
    case "recovery":
      return m.minutes.Recovery;
  }
}

export type H2hMetric = "xp" | "physical_minutes" | "completion";
export const H2H_METRICS: H2hMetric[] = ["xp", "physical_minutes", "completion"];

export function h2hScore(metric: H2hMetric, m: WeekMetrics): number {
  if (metric === "xp") return m.xp;
  if (metric === "physical_minutes") return m.minutes.Physical;
  return m.completion ?? 0;
}

export type TeamChallengeKind =
  | "break_acks"
  | "balance_days"
  | "physical_minutes"
  | "completion"
  | "perfect_days"
  | "streak";

export const TEAM_CHALLENGES: Record<TeamChallengeKind, string> = {
  break_acks: "Most break acknowledgements",
  balance_days: "Most balance-bonus days",
  physical_minutes: "Most Physical minutes",
  completion: "Highest week completion",
  perfect_days: "Most perfect days",
  streak: "Longest streak at week end",
};
export const TEAM_CHALLENGE_KINDS = Object.keys(TEAM_CHALLENGES) as TeamChallengeKind[];

export function teamChallengeScore(kind: TeamChallengeKind, m: WeekMetrics): number {
  switch (kind) {
    case "break_acks":
      return m.break_acks;
    case "balance_days":
      return m.balance_days;
    case "physical_minutes":
      return m.minutes.Physical;
    case "completion":
      return m.completion ?? 0;
    case "perfect_days":
      return m.perfect_days;
    case "streak":
      return m.streak;
  }
}

// Deterministic auto-pick from (team_id, week_start) (FNV-1a).
export function autoTeamChallenge(teamId: string, weekStart: string): TeamChallengeKind {
  let h = 0x811c9dc5;
  for (const ch of `${teamId}:${weekStart}`) {
    h ^= ch.charCodeAt(0);
    h = Math.imul(h, 0x01000193) >>> 0;
  }
  return TEAM_CHALLENGE_KINDS[h % TEAM_CHALLENGE_KINDS.length];
}

// Ranking --------------------------------------------------------------------------------------------

export interface Scored {
  id: string;
  name: string;
  score: number;
}

// Desc by score, then name; ties share a rank (1, 1, 3).
export function rankScores<T extends Scored>(rows: T[]): (T & { rank: number })[] {
  const sorted = [...rows].sort((a, b) => b.score - a.score || a.name.localeCompare(b.name));
  let rank = 0;
  return sorted.map((r, i) => {
    if (i === 0 || sorted[i - 1].score !== r.score) rank = i + 1;
    return { ...r, rank };
  });
}

// Top scorers (ties share); nobody wins with a top score of 0.
export function topScorers(rows: Scored[]): string[] {
  const best = Math.max(0, ...rows.map((r) => r.score));
  return best > 0 ? rows.filter((r) => r.score === best).map((r) => r.id) : [];
}

// Top 3 ranks of a board with a positive score.
export function podium<T extends Scored>(rows: T[]): (T & { rank: number })[] {
  return rankScores(rows).filter((r) => r.rank <= 3 && r.score > 0);
}

// Settlement outcomes ------------------------------------------------------------------------------

export const H2H_WIN_COINS = 40;
export const H2H_TIE_COINS = 15;
export const TEAM_CHALLENGE_COINS = 30;
export const TEAM_GOAL_COINS = 50;
export const MAX_OPEN_CHALLENGES_PER_WEEK = 3;

export function h2hWinner(
  challengerId: string,
  opponentId: string,
  challengerScore: number,
  opponentScore: number,
): string | null {
  if (challengerScore === opponentScore) return null;
  return challengerScore > opponentScore ? challengerId : opponentId;
}

export type GoalKind = "team_xp" | "avg_completion";
export const GOAL_RANGES: Record<GoalKind, [number, number]> = { team_xp: [100, 100000], avg_completion: [10, 100] };

export function validGoal(kind: unknown, target: unknown): kind is GoalKind {
  if (typeof kind !== "string" || !(kind in GOAL_RANGES)) return false;
  const [min, max] = GOAL_RANGES[kind as GoalKind];
  return Number.isInteger(target) && (target as number) >= min && (target as number) <= max;
}

// team_xp = sum of weekly XP; avg_completion = rounded mean of members' completion % (members without quests skipped).
export function goalProgress(kind: GoalKind, members: WeekMetrics[]): number {
  if (kind === "team_xp") return members.reduce((s, m) => s + m.xp, 0);
  const pcts = members.map((m) => m.completion).filter((c): c is number => c !== null);
  return pcts.length === 0 ? 0 : Math.round(pcts.reduce((s, c) => s + c, 0) / pcts.length);
}

export const ANNOUNCEMENT_MAX = 280;

export function validAnnouncement(body: unknown): body is string {
  return typeof body === "string" && body.trim().length >= 1 && body.trim().length <= ANNOUNCEMENT_MAX;
}
