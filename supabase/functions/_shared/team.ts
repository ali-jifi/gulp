// Team-level lazy settlement (h2h, team challenge, team goal, podium) and shared response shapes.
import type { TeamContext } from "./auth.ts";
import { type CoinGrant, grantCoins, type Players } from "./cosmetics.ts";
import { addDays, localDate, weekStart } from "./dates.ts";
import { must } from "./http.ts";
import type { PlayerCard } from "./rewards.ts";
import {
  autoTeamChallenge,
  goalProgress,
  type GoalKind,
  H2H_TIE_COINS,
  H2H_WIN_COINS,
  h2hScore,
  type H2hMetric,
  h2hWinner,
  podium,
  TEAM_CHALLENGE_COINS,
  TEAM_CHALLENGES,
  type TeamChallengeKind,
  teamChallengeScore,
  TEAM_GOAL_COINS,
  topScorers,
  weekEndedForAll,
} from "./social.ts";
import { admin } from "./supabase.ts";

// Team-level week = the owner's local Monday.
export function teamWeek(ctx: TeamContext, now: Date): string {
  return weekStart(localDate(now, ctx.owner.timezone));
}

export interface Challenge {
  id: string;
  team_id: string;
  week_start: string;
  challenger_id: string;
  opponent_id: string;
  metric: H2hMetric;
  status: "pending" | "active" | "declined" | "cancelled" | "expired" | "completed";
  challenger_score: number | null;
  opponent_score: number | null;
  winner_id: string | null;
  created_at: string;
}

export interface Goal {
  team_id: string;
  week_start: string;
  kind: GoalKind;
  target: number;
  achieved_at: string | null;
  settled_at: string | null;
}

export interface TeamChallenge {
  team_id: string;
  week_start: string;
  kind: TeamChallengeKind;
  set_by: string | null;
  settled_at: string | null;
}

async function settleChallenges(ctx: TeamContext, players: Players, current: string): Promise<void> {
  const open = must(
    await admin.from("h2h_challenges").select("*").eq("team_id", ctx.team.id).in("status", ["pending", "active"])
      .lt("week_start", current),
  ) as Challenge[];
  for (const c of open.filter((c) => weekEndedForAll(c.week_start, players.now))) {
    const settledAt = players.now.toISOString();
    if (c.status === "pending") {
      must(
        await admin.from("h2h_challenges").update({ status: "expired", settled_at: settledAt }).eq("id", c.id)
          .eq("status", "pending"),
      );
      continue;
    }
    const [cm, om, cp, op] = await Promise.all([
      players.week(c.challenger_id, c.week_start),
      players.week(c.opponent_id, c.week_start),
      players.profile(c.challenger_id),
      players.profile(c.opponent_id),
    ]);
    const cs = h2hScore(c.metric, cm);
    const os = h2hScore(c.metric, om);
    const winner = h2hWinner(c.challenger_id, c.opponent_id, cs, os);
    const grants: CoinGrant[] = winner
      ? [{
        user_id: winner,
        kind: "challenge_win",
        ref: c.id,
        amount: H2H_WIN_COINS,
        note: `You won your challenge vs ${winner === c.challenger_id ? op.display_name : cp.display_name}`,
      }]
      : [[c.challenger_id, op.display_name], [c.opponent_id, cp.display_name]].map(([user_id, other]) => ({
        user_id,
        kind: "challenge_tie",
        ref: c.id,
        amount: H2H_TIE_COINS,
        note: `Your challenge vs ${other} ended in a tie`,
      }));
    await grantCoins(grants);
    must(
      await admin.from("h2h_challenges").update({
        status: "completed",
        challenger_score: cs,
        opponent_score: os,
        winner_id: winner,
        settled_at: settledAt,
      }).eq("id", c.id).eq("status", "active"),
    );
  }
}

export async function teamChallengeStandings(ctx: TeamContext, players: Players, tc: TeamChallenge) {
  const scores = await Promise.all(ctx.members.map((m) => players.week(m.id, tc.week_start)));
  return ctx.members.map((m, i) => ({ id: m.id, name: m.display_name, score: teamChallengeScore(tc.kind, scores[i]) }));
}

async function settleTeamChallenges(ctx: TeamContext, players: Players, current: string): Promise<void> {
  const rows = must(
    await admin.from("team_challenges").select("*").eq("team_id", ctx.team.id).is("settled_at", null)
      .lt("week_start", current),
  ) as TeamChallenge[];
  for (const tc of rows.filter((r) => weekEndedForAll(r.week_start, players.now))) {
    const winners = topScorers(await teamChallengeStandings(ctx, players, tc));
    await grantCoins(winners.map((id) => ({
      user_id: id,
      kind: "team_challenge",
      ref: `${ctx.team.id}:${tc.week_start}`,
      amount: TEAM_CHALLENGE_COINS,
      note: `You won the team challenge: ${TEAM_CHALLENGES[tc.kind]}`,
    })));
    must(
      await admin.from("team_challenges").update({ winner_ids: winners, settled_at: players.now.toISOString() })
        .eq("team_id", ctx.team.id).eq("week_start", tc.week_start),
    );
  }
}

// Computes progress and, the first time the target is reached, pays every current member and records achieved_at.
export async function evaluateGoal(ctx: TeamContext, players: Players, goal: Goal): Promise<number> {
  const metrics = await Promise.all(ctx.members.map((m) => players.week(m.id, goal.week_start)));
  const progress = goalProgress(goal.kind, metrics);
  if (progress >= goal.target && !goal.achieved_at) {
    await grantCoins(ctx.members.map((m) => ({
      user_id: m.id,
      kind: "team_goal",
      ref: `${ctx.team.id}:${goal.week_start}`,
      amount: TEAM_GOAL_COINS,
      note: "Your team reached its weekly goal",
    })));
    const at = players.now.toISOString();
    must(
      await admin.from("team_goals").update({ achieved_at: at }).eq("team_id", ctx.team.id)
        .eq("week_start", goal.week_start).is("achieved_at", null),
    );
    goal.achieved_at = at;
  }
  return progress;
}

async function settleGoals(ctx: TeamContext, players: Players, current: string): Promise<void> {
  const rows = must(
    await admin.from("team_goals").select("*").eq("team_id", ctx.team.id).is("settled_at", null)
      .lt("week_start", current),
  ) as Goal[];
  for (const g of rows.filter((r) => weekEndedForAll(r.week_start, players.now))) {
    await evaluateGoal(ctx, players, g);
    must(
      await admin.from("team_goals").update({ settled_at: players.now.toISOString() }).eq("team_id", ctx.team.id)
        .eq("week_start", g.week_start),
    );
  }
}

export interface PodiumRow {
  user_id: string;
  rank: number;
  score: number;
}

// Last week's top 3 by XP: stored once the week has ended everywhere, live until then.
async function lastWeekPodium(ctx: TeamContext, players: Players, current: string): Promise<PodiumRow[]> {
  const prev = addDays(current, -7);
  const stored = must(
    await admin.from("team_podiums").select("user_id,rank,score").eq("team_id", ctx.team.id).eq("week_start", prev)
      .order("rank").order("score", { ascending: false }),
  ) as PodiumRow[];
  if (stored.length > 0) return stored;

  const metrics = await Promise.all(ctx.members.map((m) => players.week(m.id, prev)));
  const rows = podium(ctx.members.map((m, i) => ({ id: m.id, name: m.display_name, score: metrics[i].xp })))
    .map((r) => ({ user_id: r.id, rank: r.rank, score: r.score }));
  if (rows.length > 0 && weekEndedForAll(prev, players.now)) {
    must(
      await admin.from("team_podiums").upsert(rows.map((r) => ({ team_id: ctx.team.id, week_start: prev, ...r })), {
        onConflict: "team_id,week_start,user_id",
        ignoreDuplicates: true,
      }),
    );
  }
  return rows;
}

// Settles every ended week of the team; returns last week's podium for display.
export async function settleTeam(ctx: TeamContext, players: Players, current: string): Promise<PodiumRow[]> {
  const [, , , podiumRows] = await Promise.all([
    settleChallenges(ctx, players, current),
    settleTeamChallenges(ctx, players, current),
    settleGoals(ctx, players, current),
    lastWeekPodium(ctx, players, current),
  ]);
  return podiumRows;
}

// This week's team challenge, auto-picked deterministically when nobody set one.
export async function ensureTeamChallenge(ctx: TeamContext, week: string): Promise<TeamChallenge> {
  const existing = must(
    await admin.from("team_challenges").select("*").eq("team_id", ctx.team.id).eq("week_start", week).maybeSingle(),
  ) as TeamChallenge | null;
  if (existing) return existing;
  must(
    await admin.from("team_challenges").upsert({
      team_id: ctx.team.id,
      week_start: week,
      kind: autoTeamChallenge(ctx.team.id, week),
    }, { onConflict: "team_id,week_start", ignoreDuplicates: true }),
  );
  return must(
    await admin.from("team_challenges").select("*").eq("team_id", ctx.team.id).eq("week_start", week).single(),
  ) as TeamChallenge;
}

export async function challengeView(c: Challenge, callerId: string, current: string, players: Players) {
  const live = c.week_start === current && (c.status === "pending" || c.status === "active");
  const [challenger, opponent, cm, om] = await Promise.all([
    players.card(c.challenger_id),
    players.card(c.opponent_id),
    live ? players.week(c.challenger_id, c.week_start) : null,
    live ? players.week(c.opponent_id, c.week_start) : null,
  ]);
  const pending = c.status === "pending" && c.week_start === current;
  return {
    id: c.id,
    challenger,
    opponent,
    metric: c.metric,
    status: c.status,
    week_start: c.week_start,
    challenger_score: cm ? h2hScore(c.metric, cm) : c.challenger_score,
    opponent_score: om ? h2hScore(c.metric, om) : c.opponent_score,
    winner_id: c.winner_id,
    can_accept: pending && c.opponent_id === callerId,
    can_cancel: pending && c.challenger_id === callerId,
  };
}

export interface AnnouncementRow {
  id: string;
  team_id: string;
  author_id: string;
  body: string;
  created_at: string;
}

export function announcementView(a: AnnouncementRow, author: PlayerCard, canDelete: boolean) {
  return { id: a.id, author, body: a.body, created_at: a.created_at, can_delete: canDelete };
}
