// Player cards, coin/item grants and per-player lazy settlement (seasons, level items, achievements).
import type { Profile, TeamContext } from "./auth.ts";
import { addDays, localDate } from "./dates.ts";
import { must } from "./http.ts";
import {
  achievementReached,
  type CatalogItem,
  type Counters,
  type EquippedRow,
  type PlayerCard,
  toCard,
} from "./rewards.ts";
import { endedSeasons, qualifyingDays, seasonCoins, seasonEnd, seasonId, seasonStart, tierFor } from "./seasons.ts";
import { type WeekMetrics, weekMetrics, type TeamRole, type WeekQuest, type WeekXpEvent } from "./social.ts";
import { loadPlayerStats, loadQuestDays, type PlayerStats, type QuestDay, toDayStats } from "./stats.ts";
import { admin } from "./supabase.ts";

type FullStats = PlayerStats & { days: QuestDay[] };

export interface Achievement {
  id: string;
  name: string;
  description: string;
  target: number;
  coins: number;
  reward_item_id: string;
  sort: number;
}

export interface CoinGrant {
  user_id: string;
  kind: "challenge_win" | "challenge_tie" | "team_goal" | "team_challenge" | "achievement" | "season";
  ref: string;
  amount: number;
  note: string;
}

// Idempotent via unique (user_id, kind, ref).
export async function grantCoins(rows: CoinGrant[]): Promise<void> {
  if (rows.length === 0) return;
  must(await admin.from("coin_events").upsert(rows, { onConflict: "user_id,kind,ref", ignoreDuplicates: true }));
}

// Idempotent; auto-equips into empty slots (grant_items in SQL).
export async function grantItems(userId: string, items: string[]): Promise<void> {
  if (items.length === 0) return;
  must(await admin.rpc("grant_items", { p_user: userId, p_items: items }));
}

export async function loadCatalog(): Promise<CatalogItem[]> {
  return must(await admin.from("cosmetic_items").select("*").order("sort").order("id")) as CatalogItem[];
}

// Per-request cache of profiles, stats, week metrics and the catalog, so each player is loaded once.
export class Players {
  private profiles = new Map<string, Profile>();
  private stats = new Map<string, Promise<FullStats>>();
  private weeks = new Map<string, Promise<WeekMetrics>>();
  private catalog?: Promise<Map<string, CatalogItem>>;
  readonly roles = new Map<string, TeamRole>();

  constructor(readonly now = new Date()) {}

  add(p: Profile, role?: TeamRole): void {
    this.profiles.set(p.id, p);
    if (role) this.roles.set(p.id, role);
  }

  addTeam(ctx: TeamContext): void {
    this.add(ctx.owner, "owner");
    for (const m of ctx.members) this.add(m, m.team_role);
  }

  async profile(id: string): Promise<Profile> {
    let p = this.profiles.get(id);
    if (!p) {
      p = must(await admin.from("profiles").select("*").eq("id", id).single()) as Profile;
      this.profiles.set(id, p);
    }
    return p;
  }

  today(p: Profile): string {
    return localDate(this.now, p.timezone);
  }

  statsOf(id: string): Promise<FullStats> {
    let s = this.stats.get(id);
    if (!s) {
      s = this.profile(id).then((p) => loadPlayerStats(p, this.now));
      this.stats.set(id, s);
    }
    return s;
  }

  // Metrics for the Mon..Sun starting at weekStart, using the player's own local dates.
  week(id: string, weekStart: string): Promise<WeekMetrics> {
    const key = `${id}:${weekStart}`;
    let w = this.weeks.get(key);
    if (!w) {
      w = (async () => {
        const end = addDays(weekStart, 6);
        const [p, stats, quests, xp] = await Promise.all([
          this.profile(id),
          this.statsOf(id),
          admin.from("quest_instances").select("category,status,local_date,starts_at,ends_at").eq("user_id", id)
            .gte("local_date", weekStart).lte("local_date", end).then(must),
          admin.from("xp_events").select("kind,amount").eq("user_id", id).gte("local_date", weekStart)
            .lte("local_date", end).then(must),
        ]);
        return weekMetrics(
          weekStart,
          quests as WeekQuest[],
          xp as WeekXpEvent[],
          toDayStats(stats.days),
          this.today(p),
        );
      })();
      this.weeks.set(key, w);
    }
    return w;
  }

  catalogMap(): Promise<Map<string, CatalogItem>> {
    this.catalog ??= loadCatalog().then((items) => new Map(items.map((i) => [i.id, i])));
    return this.catalog;
  }

  // Grants default/level items, then reloads equipped slots so cards are current.
  async syncItems(ids: string[]): Promise<void> {
    if (ids.length === 0) return;
    must(await admin.rpc("sync_level_items", { p_users: ids }));
    await this.refreshEquipped(ids);
  }

  async refreshEquipped(ids: string[]): Promise<void> {
    const rows = must(
      await admin.from("profiles").select("id,equipped_frame,equipped_banner,equipped_badge,equipped_title").in("id", ids),
    ) as ({ id: string } & EquippedRow)[];
    for (const r of rows) {
      const p = this.profiles.get(r.id);
      if (p) this.profiles.set(r.id, { ...p, ...r });
    }
  }

  async card(id: string): Promise<PlayerCard> {
    const [p, stats, catalog] = await Promise.all([this.profile(id), this.statsOf(id), this.catalogMap()]);
    const today = this.today(p);
    const tier = tierFor(qualifyingDays(toDayStats(stats.days), seasonId(today), today));
    return toCard(p, stats.level, tier, this.roles.get(id) ?? null, catalog);
  }

  async cards(ids: string[]): Promise<Map<string, PlayerCard>> {
    const unique = [...new Set(ids)];
    const cards = await Promise.all(unique.map((id) => this.card(id)));
    return new Map(unique.map((id, i) => [id, cards[i]]));
  }
}

export async function loadCounters(userId: string, streak: number): Promise<Counters> {
  const c = must(await admin.rpc("player_counters", { p_user: userId })) as Omit<Counters, "streak">;
  return { ...c, streak };
}

export function tierLabel(tier: string): string {
  return tier[0].toUpperCase() + tier.slice(1);
}

// A month is settled once it has ended in the player's time zone plus the 6 h completion grace.
async function settleSeasons(p: Profile, now: Date): Promise<void> {
  const current = seasonId(localDate(new Date(now.getTime() - 6 * 60 * 60 * 1000), p.timezone));
  const ids = endedSeasons(seasonId(localDate(new Date(p.created_at), p.timezone)), current);
  if (ids.length === 0) return;
  const done = new Set(
    (must(await admin.from("season_results").select("season_id").eq("user_id", p.id).in("season_id", ids)) as {
      season_id: string;
    }[]).map((r) => r.season_id),
  );
  for (const id of ids.filter((s) => !done.has(s))) {
    const days = toDayStats(await loadQuestDays(p.id, seasonStart(id), seasonEnd(id)));
    const qd = qualifyingDays(days, id, seasonEnd(id));
    const tier = tierFor(qd);
    const note = `Season ${id} finished: ${tierLabel(tier)}`;
    await grantCoins([{ user_id: p.id, kind: "season", ref: id, amount: seasonCoins(tier), note }]);
    await grantItems(p.id, [`season_${tier}`]);
    must(
      await admin.from("season_results").upsert({ user_id: p.id, season_id: id, tier, qualifying_days: qd }, {
        onConflict: "user_id,season_id",
        ignoreDuplicates: true,
      }),
    );
  }
}

export interface UserSettlement {
  achievements: Achievement[];
  earned: Map<string, string>; // achievement id -> earned_at
  counters: Counters;
}

// Seasons, level items and achievements for one player. Grants are written before the "done" marker,
// so a crash halfway is completed (idempotently) on the next read.
export async function settleUser(p: Profile, players: Players): Promise<UserSettlement> {
  await settleSeasons(p, players.now);
  must(await admin.rpc("sync_level_items", { p_users: [p.id] }));

  const [stats, achievements, earnedRows] = await Promise.all([
    players.statsOf(p.id),
    admin.from("achievements").select("*").order("sort").then(must) as Promise<Achievement[]>,
    admin.from("user_achievements").select("achievement_id,earned_at").eq("user_id", p.id).then(must) as Promise<
      { achievement_id: string; earned_at: string }[]
    >,
  ]);
  const counters = await loadCounters(p.id, stats.streak_days);
  const earned = new Map(earnedRows.map((r) => [r.achievement_id, r.earned_at]));

  for (const a of achievements) {
    if (earned.has(a.id) || !achievementReached(a.id, a.target, counters)) continue;
    const note = `Achievement unlocked: ${a.name}`;
    await grantCoins([{ user_id: p.id, kind: "achievement", ref: a.id, amount: a.coins, note }]);
    await grantItems(p.id, [a.reward_item_id]);
    const row = must(
      await admin.from("user_achievements").upsert({ user_id: p.id, achievement_id: a.id }, {
        onConflict: "user_id,achievement_id",
        ignoreDuplicates: true,
      }).select("earned_at"),
    ) as { earned_at: string }[];
    earned.set(a.id, row[0]?.earned_at ?? players.now.toISOString());
  }

  await players.refreshEquipped([p.id]);
  return { achievements, earned, counters };
}

// Unseen grant messages for the player; each is returned once.
export async function takeNotices(userId: string): Promise<string[]> {
  const rows = must(
    await admin.from("coin_events").update({ notified_at: new Date().toISOString() }).eq("user_id", userId)
      .is("notified_at", null).select("note,amount,created_at"),
  ) as { note: string; amount: number; created_at: string }[];
  return rows.sort((a, b) => a.created_at.localeCompare(b.created_at))
    .map((r) => (r.amount > 0 ? `${r.note} (+${r.amount} coins)` : r.note));
}
