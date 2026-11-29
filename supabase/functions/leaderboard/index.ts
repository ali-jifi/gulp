import { getCaller, getTeamContext } from "../_shared/auth.ts";
import { Players } from "../_shared/cosmetics.ts";
import { HttpError, json, serve } from "../_shared/http.ts";
import { type PlayerStats, rankLeaderboard } from "../_shared/stats.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const ctx = await getTeamContext(caller.id);
  if (!ctx) throw new HttpError(404, "not_found", "You are not on a team");

  const players = new Players();
  players.addTeam(ctx);
  const ids = ctx.members.map((m) => m.id);
  await players.syncItems(ids);
  const loaded = await Promise.all(ids.map((id) => players.statsOf(id)));
  const stats = new Map<string, PlayerStats>(ids.map((id, i) => [id, loaded[i]]));
  const cards = await players.cards(ids);

  return json({
    team: { id: ctx.team.id, name: ctx.team.name },
    entries: rankLeaderboard(ctx.members, stats).map((e) => ({ ...e, card: cards.get(e.user_id)! })),
  });
});
