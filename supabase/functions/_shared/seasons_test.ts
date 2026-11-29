import { assert, assertEquals } from "jsr:@std/assert@1";
import {
  endedSeasons,
  isGoldOrBetter,
  nextSeasonId,
  nextTier,
  qualifyingDays,
  seasonCoins,
  seasonEnd,
  seasonId,
  tierFor,
} from "./seasons.ts";

Deno.test("tiers by qualifying days", () => {
  assertEquals([0, 7, 8, 13, 14, 19, 20, 25, 26, 31].map(tierFor), [
    "bronze",
    "bronze",
    "silver",
    "silver",
    "gold",
    "gold",
    "platinum",
    "platinum",
    "diamond",
    "diamond",
  ]);
});

Deno.test("next tier and days to next", () => {
  assertEquals(nextTier(9), { next_tier: "gold", days_to_next: 5 });
  assertEquals(nextTier(0), { next_tier: "silver", days_to_next: 8 });
  assertEquals(nextTier(26), { next_tier: null, days_to_next: null });
});

Deno.test("season coins and gold-or-better", () => {
  assertEquals(["bronze", "silver", "gold", "platinum", "diamond"].map((t) => seasonCoins(t as never)), [0, 25, 50, 100, 200]);
  assert(!isGoldOrBetter("silver"));
  assert(isGoldOrBetter("gold"));
  assert(isGoldOrBetter("diamond"));
});

Deno.test("season ids and month ends", () => {
  assertEquals(seasonId("2026-11-20"), "2026-11");
  assertEquals(nextSeasonId("2026-12"), "2027-01");
  assertEquals(seasonEnd("2026-11"), "2026-11-30");
  assertEquals(seasonEnd("2028-02"), "2028-02-29");
  assertEquals(seasonEnd("2026-12"), "2026-12-31");
});

Deno.test("ended seasons between first month and current", () => {
  assertEquals(endedSeasons("2026-11", "2026-11"), []);
  assertEquals(endedSeasons("2026-10", "2027-01"), ["2026-10", "2026-11", "2026-12"]);
  assertEquals(endedSeasons("2025-01", "2027-01", 2), ["2026-11", "2026-12"]);
});

Deno.test("qualifying days use the streak rule within the month up to asOf", () => {
  const days = [
    { date: "2026-10-31", total: 1, completed: 1 },
    { date: "2026-11-01", total: 3, completed: 3 },
    { date: "2026-11-02", total: 10, completed: 7 },
    { date: "2026-11-03", total: 10, completed: 6 },
    { date: "2026-11-04", total: 0, completed: 0 },
    { date: "2026-11-20", total: 1, completed: 1 },
  ];
  assertEquals(qualifyingDays(days, "2026-11", "2026-11-30"), 3);
  assertEquals(qualifyingDays(days, "2026-11", "2026-11-19"), 2);
});
