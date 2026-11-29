// Pure coin, achievement and player-card rules. No I/O; unit-tested in rewards_test.ts.
import type { SeasonTier } from "./seasons.ts";
import type { TeamRole } from "./social.ts";

export type Slot = "frame" | "banner" | "badge" | "title";
export const SLOTS: Slot[] = ["frame", "banner", "badge", "title"];

export interface CatalogItem {
  id: string;
  slot: Slot;
  name: string;
  description: string;
  source: "level" | "achievement" | "shop" | "season" | "default";
  art: { style: string; colors: string[]; text?: string };
  unlock_level: number | null;
  price: number | null;
  achievement_id: string | null;
  sort: number;
}

export function coinBalance(totalXp: number, coinSum: number): number {
  return Math.floor(totalXp / 10) + coinSum;
}

// All-time counters from player_counters() plus the current streak.
export interface Counters {
  total_xp: number;
  coin_sum: number;
  completed_quests: number;
  physical_minutes: number;
  balance_days: number;
  break_acks: number;
  h2h_wins: number;
  team_goals: number;
  team_challenge_wins: number;
  podiums: number;
  podium_firsts: number;
  gold_seasons: number;
  streak: number;
}

export const ACHIEVEMENT_COUNTER: Record<string, keyof Counters> = {
  first_quest: "completed_quests",
  quests_50: "completed_quests",
  quests_200: "completed_quests",
  streak_7: "streak",
  streak_30: "streak",
  balance_10: "balance_days",
  physical_20h: "physical_minutes",
  break_master: "break_acks",
  h2h_win_1: "h2h_wins",
  h2h_win_5: "h2h_wins",
  podium_any: "podiums",
  podium_first_3: "podium_firsts",
  team_goal_1: "team_goals",
  team_challenge_win: "team_challenge_wins",
  season_gold: "gold_seasons",
};

export function achievementProgress(id: string, target: number, counters: Counters): { current: number; target: number } {
  const key = ACHIEVEMENT_COUNTER[id];
  return { current: Math.min(target, key ? Number(counters[key]) || 0 : 0), target };
}

export function achievementReached(id: string, target: number, counters: Counters): boolean {
  return achievementProgress(id, target, counters).current >= target;
}

export interface EquippedRow {
  equipped_frame: string | null;
  equipped_banner: string | null;
  equipped_badge: string | null;
  equipped_title: string | null;
}

export function equippedOf(p: EquippedRow): Record<Slot, string | null> {
  return { frame: p.equipped_frame, banner: p.equipped_banner, badge: p.equipped_badge, title: p.equipped_title };
}

export interface CardItem {
  id: string;
  art: CatalogItem["art"];
}

export interface PlayerCard {
  user_id: string;
  display_name: string;
  avatar_base: number | null;
  level: number;
  frame: CardItem | null;
  banner: CardItem | null;
  badge: CardItem | null;
  title: CardItem | null;
  season_tier: SeasonTier;
  team_role: TeamRole | null;
}

export function toCard(
  p: { id: string; display_name: string; avatar_base: number | null } & EquippedRow,
  level: number,
  seasonTier: SeasonTier,
  teamRole: TeamRole | null,
  catalog: Map<string, CatalogItem>,
): PlayerCard {
  const item = (id: string | null, slot: Slot): CardItem | null => {
    const c = id ? catalog.get(id) : undefined;
    return c && c.slot === slot ? { id: c.id, art: c.art } : null;
  };
  return {
    user_id: p.id,
    display_name: p.display_name,
    avatar_base: p.avatar_base,
    level,
    frame: item(p.equipped_frame, "frame"),
    banner: item(p.equipped_banner, "banner"),
    badge: item(p.equipped_badge, "badge"),
    title: item(p.equipped_title, "title"),
    season_tier: seasonTier,
    team_role: teamRole,
  };
}
