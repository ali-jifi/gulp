import { getCaller } from "../_shared/auth.ts";
import { addDays } from "../_shared/dates.ts";
import { dbError, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { loadPlayerStats, loadQuestDays, STREAK_LOOKBACK_DAYS, toDayStats } from "../_shared/stats.ts";
import { admin } from "../_shared/supabase.ts";
import { canComplete, type Category, completionWindow, computeStreak, DAILY_CAP, questAwards } from "../_shared/xp.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const questId = uuidField(await readBody(req), "quest_id");

  const quest = must(
    await admin.from("quest_instances").select("*").eq("id", questId).eq("user_id", caller.id).maybeSingle(),
  );
  if (!quest) throw new HttpError(404, "not_found", "Quest not found");
  if (quest.status !== "scheduled") throw new HttpError(409, "conflict", `Quest is already ${quest.status}`);

  const startsAt = new Date(quest.starts_at);
  const endsAt = new Date(quest.ends_at);
  if (!canComplete(startsAt, endsAt, new Date())) {
    const w = completionWindow(startsAt, endsAt);
    throw new HttpError(422, "outside_window", "Quest can't be completed right now", {
      opens_at: w.opensAt.toISOString(),
      closes_at: w.closesAt.toISOString(),
    });
  }

  const day = quest.local_date as string;
  const [days, doneToday, dayXp] = await Promise.all([
    loadQuestDays(caller.id, addDays(day, -STREAK_LOOKBACK_DAYS), day),
    admin.from("quest_instances").select("category").eq("user_id", caller.id).eq("local_date", day)
      .eq("status", "completed").then(must),
    admin.from("xp_events").select("amount,kind").eq("user_id", caller.id).eq("local_date", day).then(must),
  ]);

  // Count this completion before computing the streak.
  const stats = toDayStats(days).map((d) => d.date === day ? { ...d, completed: d.completed + 1 } : d);
  const awards = questAwards({
    category: quest.category as Category,
    durationMin: Math.round((endsAt.getTime() - startsAt.getTime()) / 60000),
    streakDays: computeStreak(stats, day),
    completedCategoriesToday: [...(doneToday as { category: Category }[]).map((r) => r.category), quest.category],
    balanceAlreadyAwarded: (dayXp as { kind: string }[]).some((r) => r.kind === "balance_bonus"),
    earnedToday: (dayXp as { amount: number }[]).reduce((s, r) => s + r.amount, 0),
  });

  const { data, error } = await admin.rpc("award_quest_completion", {
    p_user: caller.id,
    p_quest: questId,
    p_events: awards,
    p_daily_cap: DAILY_CAP,
  });
  if (error) throw dbError(error);

  const { days: _days, ...summary } = await loadPlayerStats(caller);
  const awarded = data.xp_awarded as { amount: number }[];
  return json({
    quest: data.quest,
    xp_awarded: awarded,
    xp_total_awarded: awarded.reduce((s, a) => s + a.amount, 0),
    stats: summary,
  });
});
