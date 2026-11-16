import { assertEquals } from "jsr:@std/assert@1";
import { addDays, isoWeekday, localDate, weekStart } from "./dates.ts";
import {
  applyDailyCap,
  baseQuestXp,
  canAckBreak,
  canComplete,
  canSkip,
  computeStreak,
  type DayStat,
  earnsBalanceBonus,
  levelForXp,
  maxBreaksForBlock,
  questAwards,
  streakBonusPct,
  unlockedCosmetics,
  xpForLevel,
} from "./xp.ts";

Deno.test("rates per 30 min, prorated and rounded half up", () => {
  assertEquals(baseQuestXp("Physical", 30), 15);
  assertEquals(baseQuestXp("Physical", 45), 23);
  assertEquals(baseQuestXp("Mechanics", 60), 24);
  assertEquals(baseQuestXp("Review", 15), 6);
  assertEquals(baseQuestXp("Game", 180), 60);
  assertEquals(baseQuestXp("Game", 45), 15);
});

Deno.test("recovery is 5 flat regardless of duration", () => {
  assertEquals(baseQuestXp("Recovery", 15), 5);
  assertEquals(baseQuestXp("Recovery", 240), 5);
});

Deno.test("daily cap clamps in order and drops zero awards", () => {
  const awards = [{ kind: "quest" as const, amount: 60 }, { kind: "balance_bonus" as const, amount: 20 }];
  assertEquals(applyDailyCap(awards, 0), awards);
  assertEquals(applyDailyCap(awards, 200), [{ kind: "quest", amount: 50 }]);
  assertEquals(applyDailyCap(awards, 180), [{ kind: "quest", amount: 60 }, { kind: "balance_bonus", amount: 10 }]);
  assertEquals(applyDailyCap(awards, 250), []);
  assertEquals(applyDailyCap(awards, 300), []);
});

Deno.test("balance bonus needs Game or Mechanics plus Physical", () => {
  assertEquals(earnsBalanceBonus(["Game", "Physical"]), true);
  assertEquals(earnsBalanceBonus(["Mechanics", "Physical"]), true);
  assertEquals(earnsBalanceBonus(["Review", "Physical"]), false);
  assertEquals(earnsBalanceBonus(["Game", "Mechanics"]), false);
  assertEquals(earnsBalanceBonus([]), false);
});

Deno.test("balance bonus is awarded once per day", () => {
  const input = {
    category: "Physical" as const,
    durationMin: 30,
    streakDays: 0,
    completedCategoriesToday: ["Game" as const, "Physical" as const],
    earnedToday: 0,
  };
  assertEquals(questAwards({ ...input, balanceAlreadyAwarded: false }), [
    { kind: "quest", amount: 15 },
    { kind: "balance_bonus", amount: 20 },
  ]);
  assertEquals(questAwards({ ...input, balanceAlreadyAwarded: true }), [{ kind: "quest", amount: 15 }]);
});

Deno.test("streak bonus: +10% per full 7 days, capped at 30%", () => {
  assertEquals(streakBonusPct(0), 0);
  assertEquals(streakBonusPct(6), 0);
  assertEquals(streakBonusPct(7), 10);
  assertEquals(streakBonusPct(13), 10);
  assertEquals(streakBonusPct(14), 20);
  assertEquals(streakBonusPct(21), 30);
  assertEquals(streakBonusPct(100), 30);
});

Deno.test("streak bonus applies to base quest XP only, cap applies to total", () => {
  const awards = questAwards({
    category: "Game",
    durationMin: 120, // 40 base
    streakDays: 14, // +20% -> 8
    completedCategoriesToday: ["Game", "Physical"],
    balanceAlreadyAwarded: false,
    earnedToday: 0,
  });
  assertEquals(awards, [
    { kind: "quest", amount: 40 },
    { kind: "streak_bonus", amount: 8 },
    { kind: "balance_bonus", amount: 20 },
  ]);
  const capped = questAwards({
    category: "Game",
    durationMin: 120,
    streakDays: 14,
    completedCategoriesToday: ["Game"],
    balanceAlreadyAwarded: false,
    earnedToday: 205,
  });
  assertEquals(capped, [{ kind: "quest", amount: 40 }, { kind: "streak_bonus", amount: 5 }]);
});

Deno.test("streak bonus rounds half up (Physical 45 min at +10%)", () => {
  const awards = questAwards({
    category: "Physical",
    durationMin: 45, // 23 base -> 2.3 -> 2
    streakDays: 7,
    completedCategoriesToday: ["Physical"],
    balanceAlreadyAwarded: false,
    earnedToday: 0,
  });
  assertEquals(awards, [{ kind: "quest", amount: 23 }, { kind: "streak_bonus", amount: 2 }]);
  assertEquals(
    questAwards({
      category: "Game",
      durationMin: 75,
      streakDays: 7,
      completedCategoriesToday: ["Game"],
      balanceAlreadyAwarded: false,
      earnedToday: 0,
    }),
    [{ kind: "quest", amount: 25 }, { kind: "streak_bonus", amount: 3 }], // 2.5 -> 3
  );
});

function days(start: string, spec: Array<[number, number]>): DayStat[] {
  return spec.map(([total, completed], i) => ({ date: addDays(start, i), total, completed }));
}

Deno.test("streak counts days at >= 70% and stops at the first failing day", () => {
  // 7 of 10 = 70% counts; 2 of 3 = 66% breaks.
  const d = days("2026-11-01", [[3, 3], [3, 2], [10, 7], [2, 2], [1, 1]]);
  assertEquals(computeStreak(d, "2026-11-05"), 3);
});

Deno.test("days without quests neither count nor break the streak", () => {
  const d = days("2026-11-01", [[2, 2], [0, 0], [3, 3]]).filter((x) => x.total > 0);
  assertEquals(computeStreak(d, "2026-11-03"), 2);
  assertEquals(computeStreak(days("2026-11-01", [[2, 2], [0, 0], [3, 3]]), "2026-11-03"), 2);
});

Deno.test("unfinished today never breaks the streak but counts once it qualifies", () => {
  const past = days("2026-11-01", [[2, 2], [2, 2]]);
  assertEquals(computeStreak([...past, { date: "2026-11-03", total: 3, completed: 0 }], "2026-11-03"), 2);
  assertEquals(computeStreak([...past, { date: "2026-11-03", total: 3, completed: 3 }], "2026-11-03"), 3);
});

Deno.test("skipped, missed and scheduled quests count against a past day", () => {
  // total includes them; 1 of 4 completed fails the 70% threshold.
  const d = days("2026-11-01", [[2, 2], [4, 1], [2, 2]]);
  assertEquals(computeStreak(d, "2026-11-03"), 1);
});

Deno.test("streak ignores days after asOf", () => {
  const d = days("2026-11-01", [[1, 1], [1, 1], [1, 0]]);
  assertEquals(computeStreak(d, "2026-11-02"), 2);
});

Deno.test("completion window: from 50% elapsed to 6h after end, inclusive", () => {
  const start = new Date("2026-11-10T18:00:00Z");
  const end = new Date("2026-11-10T20:00:00Z");
  assertEquals(canComplete(start, end, new Date("2026-11-10T18:59:59Z")), false);
  assertEquals(canComplete(start, end, new Date("2026-11-10T19:00:00Z")), true);
  assertEquals(canComplete(start, end, new Date("2026-11-11T02:00:00Z")), true);
  assertEquals(canComplete(start, end, new Date("2026-11-11T02:00:01Z")), false);
});

Deno.test("skip allowed until 6h after end", () => {
  const end = new Date("2026-11-10T20:00:00Z");
  assertEquals(canSkip(end, new Date("2026-11-09T00:00:00Z")), true);
  assertEquals(canSkip(end, new Date("2026-11-11T02:00:00Z")), true);
  assertEquals(canSkip(end, new Date("2026-11-11T02:00:01Z")), false);
});

Deno.test("breaks: only during play quests, bounded count", () => {
  const start = new Date("2026-11-10T18:00:00Z");
  const end = new Date("2026-11-10T20:00:00Z");
  assertEquals(canAckBreak("Game", start, end, new Date("2026-11-10T19:00:00Z")), true);
  assertEquals(canAckBreak("Mechanics", start, end, new Date("2026-11-10T21:00:00Z")), true);
  assertEquals(canAckBreak("Game", start, end, new Date("2026-11-10T21:00:01Z")), false);
  assertEquals(canAckBreak("Game", start, end, new Date("2026-11-10T17:59:00Z")), false);
  assertEquals(canAckBreak("Physical", start, end, new Date("2026-11-10T19:00:00Z")), false);
  assertEquals(maxBreaksForBlock(120, 60), 2);
  assertEquals(maxBreaksForBlock(45, 60), 1);
  assertEquals(maxBreaksForBlock(180, 30), 6);
});

Deno.test("levels: XP(n) = 50n(n-1)", () => {
  assertEquals(xpForLevel(1), 0);
  assertEquals(xpForLevel(2), 100);
  assertEquals(xpForLevel(4), 600);
  assertEquals(xpForLevel(6), 1500);
  assertEquals(levelForXp(0), 1);
  assertEquals(levelForXp(99), 1);
  assertEquals(levelForXp(100), 2);
  assertEquals(levelForXp(599), 3);
  assertEquals(levelForXp(600), 4);
  assertEquals(levelForXp(1500), 6);
  assertEquals(unlockedCosmetics(1), []);
  assertEquals(unlockedCosmetics(4), ["frame", "banner"]);
  assertEquals(unlockedCosmetics(7), ["frame", "banner", "badge"]);
});

Deno.test("dates: local date, ISO weekday and Monday week start", () => {
  assertEquals(localDate(new Date("2026-11-16T03:00:00Z"), "America/Chicago"), "2026-11-15");
  assertEquals(isoWeekday("2026-11-15"), 7);
  assertEquals(isoWeekday("2026-11-16"), 1);
  assertEquals(weekStart("2026-11-15"), "2026-11-09");
  assertEquals(weekStart("2026-11-16"), "2026-11-16");
});
