import { getCaller, getTeamContext } from "../_shared/auth.ts";
import { Players, settleUser, takeNotices } from "../_shared/cosmetics.ts";
import { addDays, localDate, weekStart } from "../_shared/dates.ts";
import { HttpError, json, must, serve } from "../_shared/http.ts";
import {
  boardScore,
  BOARDS,
  canDeleteAnnouncement,
  rankScores,
  TEAM_CHALLENGES,
  teamCan,
  teamChallengeChangeable,
} from "../_shared/social.ts";
import { admin } from "../_shared/supabase.ts";
import {
  type AnnouncementRow,
  announcementView,
  type Challenge,
  challengeView,
  ensureTeamChallenge,
  evaluateGoal,
  type Goal,
  settleTeam,
  teamChallengeStandings,
  teamWeek,
} from "../_shared/team.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const ctx = await getTeamContext(caller.id);
  if (!ctx) throw new HttpError(404, "not_found", "You are not on a team");

  const players = new Players();
  players.addTeam(ctx);
  const week = teamWeek(ctx, players.now);

  // Settlement first so this response (and the notices) reflect it.
  const podiumRows = await settleTeam(ctx, players, week);
  await settleUser(caller, players);
  await players.syncItems([ctx.owner.id, ...ctx.members.map((m) => m.id)]);

  const [goalRow, announcements, challenges, teamChallenge] = await Promise.all([
    admin.from("team_goals").select("*").eq("team_id", ctx.team.id).eq("week_start", week).maybeSingle().then(must),
    admin.from("announcements").select("*").eq("team_id", ctx.team.id).order("created_at", { ascending: false })
      .limit(20).then(must),
    admin.from("h2h_challenges").select("*").eq("team_id", ctx.team.id).gte("week_start", addDays(week, -14))
      .or(`challenger_id.eq.${caller.id},opponent_id.eq.${caller.id}`).order("created_at", { ascending: false })
      .then(must),
    ensureTeamChallenge(ctx, week),
  ]);

  const goal = goalRow as Goal | null;
  const goalProgress = goal ? await evaluateGoal(ctx, players, goal) : 0;

  const memberIds = ctx.members.map((m) => m.id);
  const anns = announcements as AnnouncementRow[];
  const cards = await players.cards([ctx.owner.id, ...memberIds, ...anns.map((a) => a.author_id)]);

  // Live boards use each member's own current week (as the existing weekly leaderboard does).
  const [current, stats] = await Promise.all([
    Promise.all(ctx.members.map((m) => players.week(m.id, weekStart(localDate(players.now, m.timezone))))),
    Promise.all(memberIds.map((id) => players.statsOf(id))),
  ]);
  const leaderboards = Object.fromEntries(BOARDS.map((board) => [
    board,
    rankScores(ctx.members.map((m, i) => ({
      id: m.id,
      name: m.display_name,
      score: boardScore(board, current[i]),
      streak: stats[i].streak_days,
    }))).map((r) => ({ rank: r.rank, player: cards.get(r.id)!, score: r.score, streak_days: r.streak })),
  ]));

  const standings = rankScores(await teamChallengeStandings(ctx, players, teamChallenge))
    .map((r) => ({ rank: r.rank, player: cards.get(r.id)!, score: r.score }));
  const podiumCards = await players.cards(podiumRows.map((r) => r.user_id));

  const body = {
    team: { id: ctx.team.id, name: ctx.team.name, invite_code: ctx.role === "owner" ? ctx.team.invite_code : null },
    my_team_role: ctx.role,
    week_start: week,
    members: ctx.members.map((m) => ({ ...cards.get(m.id)!, joined_at: m.joined_at }))
      .sort((a, b) => a.display_name.localeCompare(b.display_name)),
    owner: cards.get(ctx.owner.id)!,
    goal: goal
      ? { kind: goal.kind, target: goal.target, progress: goalProgress, achieved_at: goal.achieved_at }
      : null,
    announcements: anns.map((a) =>
      announcementView(a, cards.get(a.author_id)!, canDeleteAnnouncement(ctx.role, caller.id, a.author_id))
    ),
    team_challenge: {
      kind: teamChallenge.kind,
      label: TEAM_CHALLENGES[teamChallenge.kind],
      set_by: teamChallenge.set_by ? await players.card(teamChallenge.set_by) : null,
      can_change: teamCan(ctx.role, "set_team_challenge") &&
        teamChallengeChangeable(week, localDate(players.now, ctx.owner.timezone)),
      standings,
    },
    challenges: await Promise.all((challenges as Challenge[]).map((c) => challengeView(c, caller.id, week, players))),
    leaderboards,
    last_week_podium: podiumRows.map((r) => ({ rank: r.rank, player: podiumCards.get(r.user_id)!, score: r.score })),
    notices: await takeNotices(caller.id),
  };
  return json(body);
});
