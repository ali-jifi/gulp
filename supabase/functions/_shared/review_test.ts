import { assert, assertEquals } from "jsr:@std/assert@1";
import { buildWeeklyReview, type ReviewInput, type ReviewQuest, timeOfDay } from "./review.ts";

const WEEK = "2026-11-09"; // Monday
const PREV = "2026-11-02";
let n = 0;

function q(
  block: string,
  category: ReviewQuest["category"],
  date: string,
  hour: number,
  durationMin: number,
  status: ReviewQuest["status"],
  skip_reason: string | null = null,
): ReviewQuest {
  const start = new Date(`${date}T${String(hour).padStart(2, "0")}:00:00Z`);
  return {
    id: `q${++n}`,
    block_id: block,
    title: block,
    category,
    local_date: date,
    starts_at: start.toISOString(),
    ends_at: new Date(start.getTime() + durationMin * 60000).toISOString(),
    status,
    skip_reason: status === "skipped" ? skip_reason ?? "other" : null,
  };
}

function input(over: Partial<ReviewInput> = {}): ReviewInput {
  return {
    week_start: WEEK,
    timezone: "UTC",
    break_every_min: 60,
    as_of: "2026-11-18",
    quests: [],
    feedback: [],
    break_acks: [],
    sleep: [],
    checkins: [],
    day_stats: [],
    ...over,
  };
}

const night = (date: string, hours: number, quality: number | null = 3) => {
  const wake = new Date(`${date}T07:00:00Z`);
  return {
    local_date: date,
    bed_at: new Date(wake.getTime() - hours * 3600_000).toISOString(),
    wake_at: wake.toISOString(),
    quality,
  };
};

Deno.test("time of day buckets in the user's time zone", () => {
  assertEquals(timeOfDay("2026-11-09T08:00:00Z", "UTC"), "morning");
  assertEquals(timeOfDay("2026-11-09T13:00:00Z", "UTC"), "afternoon");
  assertEquals(timeOfDay("2026-11-09T18:00:00Z", "UTC"), "evening");
  assertEquals(timeOfDay("2026-11-09T23:00:00Z", "UTC"), "night");
  assertEquals(timeOfDay("2026-11-09T23:00:00Z", "America/Chicago"), "evening");
});

Deno.test("completion, category minutes, skips and breaks", () => {
  const game1 = q("ranked", "Game", "2026-11-09", 18, 120, "completed");
  const quests = [
    game1,
    q("ranked", "Game", "2026-11-11", 18, 120, "skipped", "school"),
    q("gym", "Physical", "2026-11-10", 7, 60, "missed"),
    q("gym", "Physical", "2026-11-12", 7, 60, "completed"),
    q("stretch", "Recovery", "2026-11-15", 23, 30, "skipped", "rest"),
    q("aim", "Mechanics", "2026-11-14", 14, 60, "completed"),
    q("ranked", "Game", "2026-11-04", 18, 60, "completed"), // previous week
  ];
  const r = buildWeeklyReview(input({
    quests,
    break_acks: [{ quest_id: game1.id }, { quest_id: game1.id }, { quest_id: game1.id }, { quest_id: null }],
    feedback: [{ quest_id: game1.id, effort: "just_right", energy: 4, performance: 3 }, {
      quest_id: quests[3].id,
      effort: "too_hard",
      energy: 2,
      performance: null,
    }],
  }));
  assertEquals(r.week_end, "2026-11-15");
  assertEquals(r.completion, { total: 6, completed: 3, skipped: 2, missed: 1, scheduled: 0, rate: 50 });
  const game = r.by_category.find((c) => c.category === "Game")!;
  assertEquals([game.total, game.completed, game.rate, game.planned_min, game.completed_min], [2, 1, 50, 240, 120]);
  assertEquals(r.screen_min_completed, 180);
  // 120-min game -> 2 breaks, 60-min mechanics -> 1; 3 acks on the game quest are capped at the expected 3 overall.
  assertEquals(r.break_ack, { expected: 3, acknowledged: 3, rate: 100 });
  assertEquals(r.skip_reasons, { sick: 0, school: 1, rest: 1, other: 0 });
  assertEquals(r.skips_by_time_of_day, { morning: 1, afternoon: 0, evening: 1, night: 1 });
  assertEquals(r.most_skipped_blocks.length, 3);
  assertEquals(r.feedback, {
    count: 2,
    avg_energy: 3,
    avg_performance: 3,
    effort: { too_easy: 0, just_right: 1, too_hard: 1 },
  });
  assertEquals(r.deltas.screen_min_completed, 120);
  assertEquals(r.deltas.completion_rate, -50);
});

Deno.test("sleep, check-ins, deltas and streak", () => {
  const r = buildWeeklyReview(input({
    sleep: [
      night("2026-11-10", 6),
      night("2026-11-11", 7, null),
      night("2026-11-12", 6.5, 2),
      night("2026-11-03", 8, 4),
    ],
    checkins: [
      { week_start: WEEK, fatigue: 3, soreness: 2, soreness_areas: ["wrists"], satisfaction: 4 },
      { week_start: PREV, fatigue: 2, soreness: 2, soreness_areas: [], satisfaction: 3 },
    ],
    day_stats: [
      { date: "2026-11-13", total: 2, completed: 2 },
      { date: "2026-11-14", total: 1, completed: 1 },
      { date: "2026-11-17", total: 1, completed: 0 }, // after the reviewed week: ignored
    ],
  }));
  assertEquals(r.sleep, { nights: 3, avg_duration_min: 390, avg_quality: 2.5 });
  assertEquals(r.checkin, { fatigue: 3, soreness: 2, soreness_areas: ["wrists"], satisfaction: 4 });
  assertEquals(r.deltas.avg_sleep_min, -90);
  assertEquals(r.deltas.fatigue, 1);
  assertEquals(r.deltas.satisfaction, 1);
  assertEquals(r.streak_days, 2);
  assert(r.flags.some((f) => f.code === "low_recovery" && f.detail.includes("390")));
});

Deno.test("burnout risk: rising screen time with falling energy, or high fatigue", () => {
  const prevQ = q("ranked", "Game", "2026-11-03", 18, 60, "completed");
  const curQ = q("ranked", "Game", "2026-11-10", 18, 180, "completed");
  const r = buildWeeklyReview(input({
    quests: [prevQ, curQ],
    feedback: [
      { quest_id: prevQ.id, effort: "just_right", energy: 4, performance: 4 },
      { quest_id: curQ.id, effort: "too_hard", energy: 2, performance: 3 },
    ],
  }));
  const f = r.flags.find((x) => x.code === "burnout_risk");
  assert(f && f.detail.includes("energy fell"));

  const calm = buildWeeklyReview(input({ quests: [prevQ, curQ] }));
  assert(!calm.flags.some((x) => x.code === "burnout_risk"));

  const tired = buildWeeklyReview(input({
    checkins: [{ week_start: WEEK, fatigue: 4, soreness: 5, soreness_areas: ["back"], satisfaction: 2 }],
  }));
  assertEquals(tired.flags.find((x) => x.code === "burnout_risk")?.detail, "fatigue 4/5; soreness 5/5");
});

Deno.test("block flags use the last 3 finished occurrences", () => {
  const easy = [
    q("aim", "Mechanics", "2026-10-28", 17, 60, "completed"),
    q("aim", "Mechanics", "2026-11-04", 17, 60, "completed"),
    q("aim", "Mechanics", "2026-11-11", 17, 60, "completed"),
  ];
  const quests = [
    q("gym", "Physical", "2026-10-27", 7, 60, "completed"),
    q("gym", "Physical", "2026-11-03", 7, 60, "skipped"),
    q("gym", "Physical", "2026-11-10", 7, 60, "missed"),
    q("gym", "Physical", "2026-11-17", 7, 60, "scheduled"), // after the week: ignored
    q("old", "Physical", "2026-10-20", 7, 60, "missed"), // not in the reviewed week: not flagged
    q("old", "Physical", "2026-10-27", 7, 60, "missed"),
    q("ranked", "Game", "2026-10-21", 18, 60, "skipped"),
    q("ranked", "Game", "2026-10-28", 18, 60, "skipped"),
    q("ranked", "Game", "2026-11-04", 18, 60, "completed"),
    q("ranked", "Game", "2026-11-11", 18, 60, "completed"),
    q("ranked", "Game", "2026-11-13", 18, 60, "completed"),
    ...easy,
  ];
  const r = buildWeeklyReview(input({
    quests,
    feedback: [
      { quest_id: easy[0].id, effort: "too_easy", energy: 4, performance: 4 },
      { quest_id: easy[1].id, effort: "too_easy", energy: 4, performance: 4 },
      { quest_id: easy[2].id, effort: "just_right", energy: 4, performance: 4 },
    ],
  }));
  const codes = r.flags.filter((f) => f.block_id).map((f) => `${f.code}:${f.block_id}`).sort();
  assertEquals(codes, ["block_too_easy:aim", "block_too_hard_or_badly_timed:gym"]);
  assertEquals(r.flags.find((f) => f.block_id === "gym")?.detail, "skipped or missed 2 of the last 3 times");
});

Deno.test("low recovery from skipped Recovery and ignored breaks; empty week is quiet", () => {
  const quests = [
    q("stretch", "Recovery", "2026-11-09", 21, 30, "skipped"),
    q("stretch", "Recovery", "2026-11-12", 21, 30, "missed"),
    q("ranked", "Game", "2026-11-10", 18, 120, "completed"),
  ];
  const r = buildWeeklyReview(input({ quests }));
  const low = r.flags.find((f) => f.code === "low_recovery")!;
  assert(low.detail.includes("Recovery completion 0%") && low.detail.includes("break acknowledgement 0%"));

  const empty = buildWeeklyReview(input());
  assertEquals(empty.flags, []);
  assertEquals(empty.completion.rate, null);
  assertEquals(empty.deltas.screen_min_completed, null);
});
