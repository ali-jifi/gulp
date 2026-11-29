import { getCaller, getTeamContext, type Profile, type TeamContext } from "../_shared/auth.ts";
import { Players } from "../_shared/cosmetics.ts";
import { localDate } from "../_shared/dates.ts";
import { dbError, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import {
  canDeleteAnnouncement,
  H2H_METRICS,
  type H2hMetric,
  MAX_OPEN_CHALLENGES_PER_WEEK,
  MEMBER_ROLES,
  type MemberRole,
  TEAM_CHALLENGE_KINDS,
  type TeamChallengeKind,
  teamCan,
  teamChallengeChangeable,
  type TeamPermission,
  validAnnouncement,
  validGoal,
} from "../_shared/social.ts";
import { admin } from "../_shared/supabase.ts";
import { type AnnouncementRow, announcementView, type Challenge, challengeView, teamWeek } from "../_shared/team.ts";

type Body = Record<string, unknown>;

function forbidden(message: string): never {
  throw new HttpError(403, "forbidden", message);
}

function conflict(message: string): never {
  throw new HttpError(409, "conflict", message);
}

function bad(message: string): never {
  throw new HttpError(400, "invalid_request", message);
}

async function teamOf(userId: string): Promise<TeamContext> {
  const ctx = await getTeamContext(userId);
  if (!ctx) throw new HttpError(404, "not_found", "You are not on a team");
  return ctx;
}

function requireRole(ctx: TeamContext, permission: TeamPermission): void {
  if (!teamCan(ctx.role, permission)) forbidden("Your team role doesn't allow this");
}

function memberOf(ctx: TeamContext, userId: string) {
  const m = ctx.members.find((x) => x.id === userId);
  if (!m) throw new HttpError(404, "not_found", "User is not a member of your team");
  return m;
}

async function loadChallenge(ctx: TeamContext, id: string): Promise<Challenge> {
  const c = must(
    await admin.from("h2h_challenges").select("*").eq("id", id).eq("team_id", ctx.team.id).maybeSingle(),
  ) as Challenge | null;
  if (!c) throw new HttpError(404, "not_found", "Challenge not found");
  return c;
}

async function updateChallenge(c: Challenge, patch: Record<string, unknown>): Promise<Challenge> {
  const rows = must(
    await admin.from("h2h_challenges").update(patch).eq("id", c.id).eq("status", "pending").select(),
  ) as Challenge[];
  if (rows.length === 0) conflict("Challenge is no longer pending");
  return rows[0];
}

async function respondChallenge(ctx: TeamContext, callerId: string, body: Body, mode: "respond" | "cancel") {
  const c = await loadChallenge(ctx, uuidField(body, "challenge_id"));
  const players = new Players();
  players.addTeam(ctx);
  const week = teamWeek(ctx, players.now);
  if (mode === "respond" && c.opponent_id !== callerId) forbidden("Only the challenged player can respond");
  if (mode === "cancel" && c.challenger_id !== callerId) forbidden("Only the challenger can cancel");
  if (c.status !== "pending" || c.week_start !== week) conflict("Challenge is no longer pending");

  let patch: Record<string, unknown> = { status: "cancelled", responded_at: players.now.toISOString() };
  if (mode === "respond") {
    if (typeof body.accept !== "boolean") bad("accept must be a boolean");
    patch = { status: body.accept ? "active" : "declined", responded_at: players.now.toISOString() };
  }
  return { ok: true, challenge: await challengeView(await updateChallenge(c, patch), callerId, week, players) };
}

const actions: Record<string, (caller: Profile, body: Body) => Promise<unknown>> = {
  async remove_member(caller, body) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "manage_roster");
    const m = memberOf(ctx, uuidField(body, "user_id"));
    // The team_members delete trigger deactivates the member's coach-assigned blocks.
    must(await admin.from("team_members").delete().eq("team_id", ctx.team.id).eq("user_id", m.id));
    return { ok: true };
  },

  async leave(caller) {
    const ctx = await teamOf(caller.id);
    if (ctx.role === "owner") conflict("The team owner can't leave the team");
    must(await admin.from("team_members").delete().eq("team_id", ctx.team.id).eq("user_id", caller.id));
    return { ok: true };
  },

  async regenerate_code(caller) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "manage_roster");
    for (let attempt = 0; attempt < 5; attempt++) {
      const code = must(await admin.rpc("gen_invite_code")) as string;
      const { error } = await admin.from("teams").update({ invite_code: code }).eq("id", ctx.team.id);
      if (!error) return { ok: true, invite_code: code };
      if (error.code !== "23505") throw dbError(error);
    }
    throw new HttpError(500, "internal", "Could not allocate an invite code");
  },

  async set_team_role(caller, body) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "manage_roster");
    const m = memberOf(ctx, uuidField(body, "user_id"));
    const role = body.team_role as MemberRole;
    if (!MEMBER_ROLES.includes(role)) bad(`team_role must be one of ${MEMBER_ROLES.join(", ")}`);
    if (role === "captain") {
      must(
        await admin.from("team_members").update({ team_role: "member" }).eq("team_id", ctx.team.id)
          .eq("team_role", "captain").neq("user_id", m.id),
      );
    }
    must(await admin.from("team_members").update({ team_role: role }).eq("team_id", ctx.team.id).eq("user_id", m.id));
    return { ok: true };
  },

  async set_goal(caller, body) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "set_goal");
    if (!validGoal(body.kind, body.target)) {
      bad("kind must be team_xp (target 100-100000) or avg_completion (target 10-100)");
    }
    const week = teamWeek(ctx, new Date());
    const existing = must(
      await admin.from("team_goals").select("achieved_at").eq("team_id", ctx.team.id).eq("week_start", week)
        .maybeSingle(),
    );
    if (existing?.achieved_at) conflict("This week's goal was already achieved");
    must(
      await admin.from("team_goals").upsert({
        team_id: ctx.team.id,
        week_start: week,
        kind: body.kind,
        target: body.target,
        set_by: caller.id,
      }, { onConflict: "team_id,week_start" }),
    );
    return { ok: true };
  },

  async post_announcement(caller, body) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "post_announcement");
    if (!validAnnouncement(body.body)) bad("body must be 1-280 characters");
    const row = must(
      await admin.from("announcements").insert({ team_id: ctx.team.id, author_id: caller.id, body: body.body.trim() })
        .select().single(),
    ) as AnnouncementRow;
    const players = new Players();
    players.addTeam(ctx);
    return { ok: true, announcement: announcementView(row, await players.card(caller.id), true) };
  },

  async delete_announcement(caller, body) {
    const ctx = await teamOf(caller.id);
    const id = uuidField(body, "announcement_id");
    const a = must(
      await admin.from("announcements").select("author_id").eq("id", id).eq("team_id", ctx.team.id).maybeSingle(),
    );
    if (!a) throw new HttpError(404, "not_found", "Announcement not found");
    if (!canDeleteAnnouncement(ctx.role, caller.id, a.author_id)) forbidden("You can't delete this announcement");
    must(await admin.from("announcements").delete().eq("id", id));
    return { ok: true };
  },

  async set_team_challenge(caller, body) {
    const ctx = await teamOf(caller.id);
    requireRole(ctx, "set_team_challenge");
    const kind = body.kind as TeamChallengeKind;
    if (!TEAM_CHALLENGE_KINDS.includes(kind)) bad(`kind must be one of ${TEAM_CHALLENGE_KINDS.join(", ")}`);
    const now = new Date();
    const week = teamWeek(ctx, now);
    if (!teamChallengeChangeable(week, localDate(now, ctx.owner.timezone))) {
      conflict("The team challenge can only be changed before Wednesday");
    }
    must(
      await admin.from("team_challenges").upsert({ team_id: ctx.team.id, week_start: week, kind, set_by: caller.id }, {
        onConflict: "team_id,week_start",
      }),
    );
    return { ok: true };
  },

  async challenge_create(caller, body) {
    const ctx = await teamOf(caller.id);
    if (ctx.role === "owner") forbidden("The team owner can't take part in challenges");
    const opponentId = uuidField(body, "opponent_id");
    if (opponentId === caller.id) bad("You can't challenge yourself");
    memberOf(ctx, opponentId);
    const metric = body.metric as H2hMetric;
    if (!H2H_METRICS.includes(metric)) bad(`metric must be one of ${H2H_METRICS.join(", ")}`);

    const players = new Players();
    players.addTeam(ctx);
    const week = teamWeek(ctx, players.now);
    const { count, error } = await admin.from("h2h_challenges").select("id", { count: "exact", head: true })
      .eq("challenger_id", caller.id).eq("week_start", week).in("status", ["pending", "active"]);
    if (error) throw dbError(error);
    if ((count ?? 0) >= MAX_OPEN_CHALLENGES_PER_WEEK) {
      conflict(`You can have at most ${MAX_OPEN_CHALLENGES_PER_WEEK} open challenges per week`);
    }

    const { data, error: insertError } = await admin.from("h2h_challenges").insert({
      team_id: ctx.team.id,
      week_start: week,
      challenger_id: caller.id,
      opponent_id: opponentId,
      metric,
    }).select().single();
    if (insertError?.code === "23505") conflict("There is already an open challenge between you two this week");
    if (insertError) throw dbError(insertError);
    return { ok: true, challenge: await challengeView(data as Challenge, caller.id, week, players) };
  },

  async challenge_respond(caller, body) {
    return respondChallenge(await teamOf(caller.id), caller.id, body, "respond");
  },

  async challenge_cancel(caller, body) {
    return respondChallenge(await teamOf(caller.id), caller.id, body, "cancel");
  },

  async set_account_role(caller, body) {
    const role = body.role;
    if (role !== "athlete" && role !== "coach") bad("role must be athlete or coach");
    if (await getTeamContext(caller.id)) conflict("Leave your team (or delete it) before changing your role");
    must(await admin.from("profiles").update({ role }).eq("id", caller.id));
    return { ok: true };
  },
};

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const name = body.action;
  if (typeof name !== "string" || !Object.hasOwn(actions, name)) {
    bad(`action must be one of ${Object.keys(actions).join(", ")}`);
  }
  return json(await actions[name](caller, body));
});
