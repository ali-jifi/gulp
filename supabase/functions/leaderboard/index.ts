import { getCaller, getTeamFor, getTeamMembers } from "../_shared/auth.ts";
import { HttpError, json, serve } from "../_shared/http.ts";
import { loadPlayerStats, type PlayerStats, rankLeaderboard } from "../_shared/stats.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const team = await getTeamFor(caller.id);
  if (!team) throw new HttpError(404, "not_found", "You are not on a team");

  const members = await getTeamMembers(team.id);
  const loaded = await Promise.all(members.map((m) => loadPlayerStats(m)));
  const stats = new Map<string, PlayerStats>(members.map((m, i) => [m.id, loaded[i]]));

  return json({ team: { id: team.id, name: team.name }, entries: rankLeaderboard(members, stats) });
});
