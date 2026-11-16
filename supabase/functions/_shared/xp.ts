// Pure gamification rules (spec: "Gamification rules"). No I/O; unit-tested in xp_test.ts.

export type Category = "Game" | "Mechanics" | "Review" | "Physical" | "Recovery";
export type XpKind = "quest" | "balance_bonus" | "streak_bonus" | "break";

export interface Award {
  kind: XpKind;
  amount: number;
}

export interface DayStat {
  date: string; // YYYY-MM-DD, owner's local date
  total: number;
  completed: number;
}

export const RATE_PER_30_MIN: Record<Exclude<Category, "Recovery">, number> = {
  Physical: 15,
  Mechanics: 12,
  Review: 12,
  Game: 10,
};
export const RECOVERY_XP = 5;
export const BREAK_XP = 5;
export const BALANCE_BONUS_XP = 20;
export const DAILY_CAP = 250;
export const STREAK_STEP_DAYS = 7;
export const STREAK_STEP_PCT = 10;
export const STREAK_MAX_PCT = 30;
export const COMPLETION_OPEN_FRACTION = 0.5;
export const COMPLETION_GRACE_MS = 6 * 60 * 60 * 1000;
export const BREAK_ACK_GRACE_MS = 60 * 60 * 1000;
export const COSMETIC_UNLOCKS = [
  { slot: "frame", level: 2 },
  { slot: "banner", level: 4 },
  { slot: "badge", level: 6 },
] as const;

export function baseQuestXp(category: Category, durationMin: number): number {
  if (category === "Recovery") return RECOVERY_XP;
  return Math.round((RATE_PER_30_MIN[category] * durationMin) / 30);
}

export function streakBonusPct(streakDays: number): number {
  return Math.min(STREAK_MAX_PCT, Math.floor(streakDays / STREAK_STEP_DAYS) * STREAK_STEP_PCT);
}

export function dayCountsForStreak(day: DayStat): boolean {
  return day.total > 0 && day.completed * 10 >= day.total * 7;
}

// Consecutive qualifying days ending at asOf. Days without quests are skipped. asOf itself
// only adds to the streak once it qualifies; while in progress it never breaks it.
export function computeStreak(days: DayStat[], asOf: string): number {
  const sorted = days.filter((d) => d.date <= asOf && d.total > 0).sort((a, b) => b.date.localeCompare(a.date));
  let streak = 0;
  for (const day of sorted) {
    if (dayCountsForStreak(day)) streak++;
    else if (day.date !== asOf) break;
  }
  return streak;
}

export function earnsBalanceBonus(completedCategories: Category[]): boolean {
  const played = completedCategories.some((c) => c === "Game" || c === "Mechanics");
  return played && completedCategories.includes("Physical");
}

export function completionWindow(startsAt: Date, endsAt: Date): { opensAt: Date; closesAt: Date } {
  const duration = endsAt.getTime() - startsAt.getTime();
  return {
    opensAt: new Date(startsAt.getTime() + duration * COMPLETION_OPEN_FRACTION),
    closesAt: new Date(endsAt.getTime() + COMPLETION_GRACE_MS),
  };
}

export function canComplete(startsAt: Date, endsAt: Date, now: Date): boolean {
  const { opensAt, closesAt } = completionWindow(startsAt, endsAt);
  return now >= opensAt && now <= closesAt;
}

export function canSkip(endsAt: Date, now: Date): boolean {
  return now.getTime() <= endsAt.getTime() + COMPLETION_GRACE_MS;
}

// Clamps awards in order so the day's total never exceeds the cap; zero awards are dropped.
export function applyDailyCap(awards: Award[], earnedToday: number, cap = DAILY_CAP): Award[] {
  let room = Math.max(0, cap - earnedToday);
  const out: Award[] = [];
  for (const a of awards) {
    const amount = Math.min(a.amount, room);
    if (amount <= 0) continue;
    out.push({ kind: a.kind, amount });
    room -= amount;
  }
  return out;
}

export interface QuestAwardInput {
  category: Category;
  durationMin: number;
  streakDays: number; // streak as of the quest's day, including this completion
  completedCategoriesToday: Category[]; // including this quest
  balanceAlreadyAwarded: boolean;
  earnedToday: number;
}

export function streakBonusXp(baseXp: number, streakDays: number): number {
  return Math.round((baseXp * streakBonusPct(streakDays)) / 100);
}

// Streak bonus applies to the quest's base XP only (not the balance bonus); the cap applies to the total.
export function questAwards(input: QuestAwardInput): Award[] {
  const base = baseQuestXp(input.category, input.durationMin);
  const awards: Award[] = [{ kind: "quest", amount: base }];
  const bonus = streakBonusXp(base, input.streakDays);
  if (bonus > 0) awards.push({ kind: "streak_bonus", amount: bonus });
  if (!input.balanceAlreadyAwarded && earnsBalanceBonus(input.completedCategoriesToday)) {
    awards.push({ kind: "balance_bonus", amount: BALANCE_BONUS_XP });
  }
  return applyDailyCap(awards, input.earnedToday);
}

export function canAckBreak(category: Category, startsAt: Date, endsAt: Date, now: Date): boolean {
  if (category !== "Game" && category !== "Mechanics") return false;
  return now >= startsAt && now.getTime() <= endsAt.getTime() + BREAK_ACK_GRACE_MS;
}

export function maxBreaksForBlock(durationMin: number, breakEveryMin: number): number {
  return Math.max(1, Math.floor(durationMin / breakEveryMin));
}

export function xpForLevel(level: number): number {
  return 50 * level * (level - 1);
}

export function levelForXp(xp: number): number {
  let level = Math.max(1, Math.floor((1 + Math.sqrt(1 + 0.08 * Math.max(0, xp))) / 2));
  while (xpForLevel(level + 1) <= xp) level++;
  while (level > 1 && xpForLevel(level) > xp) level--;
  return level;
}

export function unlockedCosmetics(level: number): string[] {
  return COSMETIC_UNLOCKS.filter((c) => level >= c.level).map((c) => c.slot);
}
