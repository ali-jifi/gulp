// Pure season rules: calendar months in the player's time zone, tiers by qualifying (streak) days.
import { addDays } from "./dates.ts";
import { type DayStat, dayCountsForStreak } from "./xp.ts";

export type SeasonTier = "bronze" | "silver" | "gold" | "platinum" | "diamond";

export const TIERS: { tier: SeasonTier; min: number; coins: number }[] = [
  { tier: "bronze", min: 0, coins: 0 },
  { tier: "silver", min: 8, coins: 25 },
  { tier: "gold", min: 14, coins: 50 },
  { tier: "platinum", min: 20, coins: 100 },
  { tier: "diamond", min: 26, coins: 200 },
];

export function tierFor(qualifyingDays: number): SeasonTier {
  return TIERS.filter((t) => qualifyingDays >= t.min).at(-1)!.tier;
}

export function seasonCoins(tier: SeasonTier): number {
  return TIERS.find((t) => t.tier === tier)!.coins;
}

export function nextTier(qualifyingDays: number): { next_tier: SeasonTier | null; days_to_next: number | null } {
  const next = TIERS.find((t) => t.min > qualifyingDays);
  return next ? { next_tier: next.tier, days_to_next: next.min - qualifyingDays } : { next_tier: null, days_to_next: null };
}

export function isGoldOrBetter(tier: SeasonTier): boolean {
  return TIERS.findIndex((t) => t.tier === tier) >= 2;
}

export function seasonId(date: string): string {
  return date.slice(0, 7);
}

export function seasonStart(id: string): string {
  return `${id}-01`;
}

export function seasonEnd(id: string): string {
  return addDays(seasonStart(nextSeasonId(id)), -1);
}

export function nextSeasonId(id: string): string {
  const [y, m] = id.split("-").map(Number);
  return m === 12 ? `${y + 1}-01` : `${y}-${String(m + 1).padStart(2, "0")}`;
}

// Ended seasons from `firstId` up to (excluding) `currentId`, newest last, at most `limit` (the most recent ones).
export function endedSeasons(firstId: string, currentId: string, limit = 12): string[] {
  const out: string[] = [];
  for (let id = firstId; id < currentId; id = nextSeasonId(id)) out.push(id);
  return out.slice(-limit);
}

export function qualifyingDays(days: DayStat[], id: string, asOf: string): number {
  const from = seasonStart(id);
  const to = seasonEnd(id);
  return days.filter((d) => d.date >= from && d.date <= to && d.date <= asOf && dayCountsForStreak(d)).length;
}
