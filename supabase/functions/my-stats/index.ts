import { getCaller, getTeamContext } from "../_shared/auth.ts";
import { Players } from "../_shared/cosmetics.ts";
import { json, serve } from "../_shared/http.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const players = new Players();
  players.add(caller);
  const ctx = await getTeamContext(caller.id);
  if (ctx) players.addTeam(ctx);
  await players.syncItems([caller.id]);
  const { days: _days, ...stats } = await players.statsOf(caller.id);
  return json({ stats, card: await players.card(caller.id) });
});
