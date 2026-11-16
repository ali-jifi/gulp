import { getCaller } from "../_shared/auth.ts";
import { dbError, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { loadPlayerStats } from "../_shared/stats.ts";
import { admin } from "../_shared/supabase.ts";
import { BREAK_XP, canAckBreak, type Category, DAILY_CAP, maxBreaksForBlock } from "../_shared/xp.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const questId = uuidField(await readBody(req), "quest_id");

  const quest = must(
    await admin.from("quest_instances").select("*").eq("id", questId).eq("user_id", caller.id).maybeSingle(),
  );
  if (!quest) throw new HttpError(404, "not_found", "Quest not found");

  const startsAt = new Date(quest.starts_at);
  const endsAt = new Date(quest.ends_at);
  if (!canAckBreak(quest.category as Category, startsAt, endsAt, new Date())) {
    throw new HttpError(422, "outside_window", "No break is due for this quest right now");
  }

  const { data, error } = await admin.rpc("award_break", {
    p_user: caller.id,
    p_quest: questId,
    p_amount: BREAK_XP,
    p_daily_cap: DAILY_CAP,
    p_max_breaks: maxBreaksForBlock((endsAt.getTime() - startsAt.getTime()) / 60000, caller.break_every_min),
  });
  if (error) throw dbError(error);

  const { days: _days, ...summary } = await loadPlayerStats(caller);
  const awarded = data.xp_awarded as { amount: number }[];
  return json({
    quest_id: questId,
    xp_awarded: awarded,
    xp_total_awarded: awarded.reduce((s, a) => s + a.amount, 0),
    stats: summary,
  });
});
