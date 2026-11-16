import { getCaller } from "../_shared/auth.ts";
import { json, serve } from "../_shared/http.ts";
import { loadPlayerStats } from "../_shared/stats.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const { days: _days, ...stats } = await loadPlayerStats(caller);
  return json({ stats });
});
