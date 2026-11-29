import { assert, assertEquals } from "jsr:@std/assert@1";
import {
  ACHIEVEMENT_COUNTER,
  achievementProgress,
  achievementReached,
  type CatalogItem,
  coinBalance,
  type Counters,
  toCard,
} from "./rewards.ts";

const ZERO: Counters = {
  total_xp: 0,
  coin_sum: 0,
  completed_quests: 0,
  physical_minutes: 0,
  balance_days: 0,
  break_acks: 0,
  h2h_wins: 0,
  team_goals: 0,
  team_challenge_wins: 0,
  podiums: 0,
  podium_firsts: 0,
  gold_seasons: 0,
  streak: 0,
};

Deno.test("coin balance = floor(xp / 10) + events", () => {
  assertEquals(coinBalance(0, 0), 0);
  assertEquals(coinBalance(2209, 0), 220);
  assertEquals(coinBalance(2200, 40 + 15 - 120), 155);
});

Deno.test("achievement progress is capped at the target", () => {
  const c = { ...ZERO, streak: 4, completed_quests: 260, physical_minutes: 1199 };
  assertEquals(achievementProgress("streak_7", 7, c), { current: 4, target: 7 });
  assertEquals(achievementProgress("quests_200", 200, c), { current: 200, target: 200 });
  assert(achievementReached("first_quest", 1, c));
  assert(achievementReached("quests_50", 50, c));
  assert(!achievementReached("physical_20h", 1200, c));
  assert(achievementReached("physical_20h", 1200, { ...c, physical_minutes: 1200 }));
  assertEquals(achievementProgress("unknown", 3, c), { current: 0, target: 3 });
});

Deno.test("every seeded achievement maps to a counter", () => {
  const ids = [
    "first_quest",
    "quests_50",
    "quests_200",
    "streak_7",
    "streak_30",
    "balance_10",
    "physical_20h",
    "break_master",
    "h2h_win_1",
    "h2h_win_5",
    "podium_any",
    "podium_first_3",
    "team_goal_1",
    "team_challenge_win",
    "season_gold",
  ];
  assertEquals(Object.keys(ACHIEVEMENT_COUNTER).sort(), ids.sort());
});

Deno.test("player card resolves equipped items and ignores slot mismatches", () => {
  const item = (id: string, slot: CatalogItem["slot"], style: string): CatalogItem => ({
    id,
    slot,
    name: id,
    description: "",
    source: "level",
    art: { style, colors: ["#C9A227"] },
    unlock_level: 2,
    price: null,
    achievement_id: null,
    sort: 0,
  });
  const catalog = new Map([
    ["frame_laurel", item("frame_laurel", "frame", "laurel")],
    ["badge_star", item("badge_star", "badge", "star")],
  ]);
  const card = toCard(
    {
      id: "u1",
      display_name: "bali",
      avatar_base: 3,
      equipped_frame: "frame_laurel",
      equipped_banner: "badge_star",
      equipped_badge: null,
      equipped_title: "missing",
    },
    7,
    "gold",
    "captain",
    catalog,
  );
  assertEquals(card.frame, { id: "frame_laurel", art: { style: "laurel", colors: ["#C9A227"] } });
  assertEquals(card.banner, null);
  assertEquals(card.badge, null);
  assertEquals(card.title, null);
  assertEquals([card.level, card.season_tier, card.team_role], [7, "gold", "captain"]);
});
