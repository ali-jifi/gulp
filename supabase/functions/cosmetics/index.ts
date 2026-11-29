import { getCaller, getTeamContext } from "../_shared/auth.ts";
import { Players, settleUser, takeNotices } from "../_shared/cosmetics.ts";
import { json, must, serve } from "../_shared/http.ts";
import { achievementProgress, equippedOf } from "../_shared/rewards.ts";
import { nextTier, qualifyingDays, seasonEnd, seasonId, tierFor } from "../_shared/seasons.ts";
import { toDayStats } from "../_shared/stats.ts";
import { admin } from "../_shared/supabase.ts";
import { settleTeam, teamWeek } from "../_shared/team.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const players = new Players();
  players.add(caller);
  const ctx = await getTeamContext(caller.id);
  if (ctx) {
    players.addTeam(ctx);
    await settleTeam(ctx, players, teamWeek(ctx, players.now));
  }
  const { achievements, earned, counters } = await settleUser(caller, players);

  const [catalog, owned, coins, past, stats, profile, card] = await Promise.all([
    players.catalogMap(),
    admin.from("user_cosmetics").select("item_id").eq("user_id", caller.id).then(must),
    admin.rpc("coin_balance", { p_user: caller.id }).then(must),
    admin.from("season_results").select("season_id,tier,qualifying_days").eq("user_id", caller.id)
      .order("season_id", { ascending: false }).then(must),
    players.statsOf(caller.id),
    players.profile(caller.id),
    players.card(caller.id),
  ]);
  const ownedIds = new Set((owned as { item_id: string }[]).map((r) => r.item_id));

  const today = players.today(profile);
  const season = seasonId(today);
  const qd = qualifyingDays(toDayStats(stats.days), season, today);

  return json({
    coins,
    equipped: equippedOf(profile),
    items: [...catalog.values()].map((i) => ({
      id: i.id,
      slot: i.slot,
      name: i.name,
      description: i.description,
      source: i.source,
      art: i.art,
      owned: ownedIds.has(i.id),
      unlock_level: i.unlock_level,
      price: i.price,
      achievement_id: i.achievement_id,
    })),
    achievements: achievements.map((a) => ({
      id: a.id,
      name: a.name,
      description: a.description,
      coins: a.coins,
      reward_item_id: a.reward_item_id,
      earned_at: earned.get(a.id) ?? null,
      progress: earned.has(a.id) ? { current: a.target, target: a.target } : achievementProgress(a.id, a.target, counters),
    })),
    season: { id: season, qualifying_days: qd, tier: tierFor(qd), ...nextTier(qd), ends_on: seasonEnd(season) },
    past_seasons: (past as { season_id: string; tier: string; qualifying_days: number }[]).map((s) => ({
      id: s.season_id,
      tier: s.tier,
      qualifying_days: s.qualifying_days,
    })),
    card,
    notices: await takeNotices(caller.id),
  });
});
