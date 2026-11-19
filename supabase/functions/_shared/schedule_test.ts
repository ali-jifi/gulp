import { assert, assertEquals } from "jsr:@std/assert@1";
import { parseAnswers } from "./onboarding.ts";
import {
  applyChanges,
  checkBlockFields,
  type CurrentBlock,
  newIssues,
  parseHm,
  type PlanBlock,
  type ScheduleContext,
  validateSchedule,
} from "./schedule.ts";
import { answers } from "./test_fixtures.ts";

const ctx: ScheduleContext = { answers, daily_screen_cap_min: 240 };

const blk = (
  weekday: number,
  start_time: string,
  duration_min: number,
  category: PlanBlock["category"],
  title: string = category,
) => ({
  title,
  category,
  weekday,
  start_time,
  duration_min,
});
const base = [blk(1, "18:00", 90, "Game"), blk(1, "16:00", 45, "Physical"), blk(7, "11:00", 30, "Recovery")];
const messages = (bs: Parameters<typeof validateSchedule>[0], c = ctx) => validateSchedule(bs, c).map((i) => i.message);
const has = (msgs: string[], text: string) =>
  assert(msgs.some((m) => m.includes(text)), `expected "${text}" in ${JSON.stringify(msgs)}`);

Deno.test("parseHm accepts HH:MM and HH:MM:00, 24:00 only when allowed", () => {
  assertEquals(parseHm("07:30"), 450);
  assertEquals(parseHm("18:00:00"), 1080);
  assertEquals(parseHm("7:30"), null);
  assertEquals(parseHm("24:00"), null);
  assertEquals(parseHm("24:00", true), 1440);
  assertEquals(parseHm("12:60"), null);
});

Deno.test("a valid week has no issues", () => {
  assertEquals(messages(base), []);
});

Deno.test("block field rules", () => {
  assertEquals(checkBlockFields(blk(1, "18:00", 90, "Game")), []);
  has(checkBlockFields(blk(8, "18:00", 90, "Game")), "weekday");
  has(checkBlockFields({ ...blk(1, "18:00", 90, "Game"), category: "Sleep" as never }), "category");
  has(checkBlockFields(blk(1, "18:10", 90, "Game")), "15-minute boundary");
  has(checkBlockFields(blk(1, "18:00", 50, "Game")), "multiple of 15");
  has(checkBlockFields(blk(1, "18:00", 255, "Game")), "15..240");
  has(checkBlockFields(blk(1, "18:00", 10, "Game")), "15..240");
  has(checkBlockFields(blk(1, "23:30", 60, "Physical")), "midnight");
  has(checkBlockFields(blk(1, "6pm", 60, "Physical")), "HH:MM");
  has(checkBlockFields({ ...blk(1, "18:00", 60, "Game"), title: "" }), "title");
});

Deno.test("sleep, wind-down and busy windows", () => {
  has(messages([...base, blk(2, "06:30", 30, "Physical")]), "overlaps sleep");
  // Screen block ending 23:15 hits the 30-min wind-down before 23:30; a Physical block may run until bedtime.
  has(messages([...base, blk(2, "22:00", 75, "Game")]), "wind-down");
  assertEquals(messages([...base, blk(2, "22:45", 45, "Physical")]), []);
  has(messages([...base, blk(1, "14:00", 60, "Physical")]), "busy window 09:00-15:00");
  assertEquals(messages([...base, blk(1, "15:00", 45, "Mechanics")]), []);
});

Deno.test("sleep after midnight wraps correctly", () => {
  const late = { ...ctx, answers: { ...answers, sleep: { bed: "00:30", wake: "08:30" } } };
  assertEquals(messages([...base, blk(2, "23:15", 45, "Game")], late), []);
  const lateish = { ...ctx, answers: { ...answers, sleep: { bed: "00:15", wake: "08:30" } } };
  has(messages([...base, blk(2, "23:15", 45, "Game")], lateish), "wind-down");
  has(messages([...base, blk(2, "08:00", 30, "Physical")], late), "overlaps sleep");
});

Deno.test("overlaps between blocks and with locked coach blocks", () => {
  has(messages([...base, blk(1, "19:00", 30, "Review")]), "overlaps");
  const locked = { ...blk(3, "18:00", 60, "Game", "Scrims"), id: "c1", locked: true };
  has(messages([...base, locked, blk(3, "18:30", 30, "Review")]), "coach-assigned");
  const locked2 = { ...blk(3, "18:30", 60, "Game"), id: "c2", locked: true };
  assertEquals(messages([...base, locked, locked2]), [], "locked-locked overlaps are the coach's business");
});

Deno.test("daily screen cap counts Game, Mechanics, Review and locked blocks", () => {
  const capped = { ...ctx, daily_screen_cap_min: 120 };
  has(messages([...base, blk(1, "20:00", 45, "Review")], capped), "exceeds the daily screen cap of 120");
  assertEquals(messages([...base, blk(1, "20:00", 30, "Review")], capped).filter((m) => m.includes("cap")), []);
  const locked = { ...blk(2, "17:00", 120, "Game"), id: "c", locked: true };
  has(messages([...base, locked, blk(2, "20:00", 15, "Mechanics")], capped), "Tue: 135 min");
});

Deno.test("availability per day; locked minutes reduce the budget", () => {
  has(messages([...base, blk(7, "13:00", 120, "Game")]), "Sun: 150 min scheduled but only 120 min available");
  const locked = { ...blk(7, "15:00", 90, "Game"), id: "c", locked: true };
  has(messages([...base, locked, blk(7, "13:00", 15, "Physical")]), "only 30 min available");
  const off = { ...ctx, answers: { ...answers, available_minutes_per_day: [180, 0, 180, 180, 180, 240, 120] } };
  has(messages([...base, blk(2, "18:00", 30, "Physical")], off), "Tue: 30 min scheduled but only 0");
});

Deno.test("week must include Physical and Recovery (locked blocks count)", () => {
  const msgs = messages([blk(1, "18:00", 90, "Game")]);
  has(msgs, "Physical");
  has(msgs, "Recovery");
  const locked = { ...blk(7, "11:00", 30, "Recovery"), id: "c", locked: true };
  assertEquals(messages([blk(1, "18:00", 90, "Game"), blk(2, "18:00", 30, "Physical"), locked]), []);
});

const current: CurrentBlock[] = [
  { ...blk(1, "18:00", 90, "Game"), id: "own1", locked: false },
  { ...blk(1, "16:00", 45, "Physical"), id: "own2", locked: false },
  { ...blk(7, "11:00", 30, "Recovery"), id: "own3", locked: false },
  { ...blk(3, "18:00", 120, "Game", "Team scrims"), id: "coach1", locked: true },
];

Deno.test("applyChanges applies add/remove/modify and protects locked blocks", () => {
  const r = applyChanges(current, [
    { action: "remove", block_id: "own2", after: null, reason: "", guideline_ids: [] },
    { action: "modify", block_id: "own1", after: blk(2, "18:00", 60, "Game"), reason: "", guideline_ids: [] },
    { action: "add", block_id: null, after: blk(4, "07:45", 30, "Physical"), reason: "", guideline_ids: [] },
  ]);
  assertEquals(r.errors, []);
  assertEquals(r.blocks.map((b) => `${b.id ?? "new"}@${b.weekday}`).sort(), ["coach1@3", "new@4", "own1@2", "own3@7"]);

  const bad = applyChanges(current, [
    { action: "modify", block_id: "coach1", after: blk(3, "19:00", 60, "Game"), reason: "", guideline_ids: [] },
    { action: "remove", block_id: "nope", after: null, reason: "", guideline_ids: [] },
    { action: "remove", block_id: "own1", after: null, reason: "", guideline_ids: [] },
    { action: "modify", block_id: "own1", after: blk(2, "18:00", 60, "Game"), reason: "", guideline_ids: [] },
    { action: "add", block_id: null, after: null, reason: "", guideline_ids: [] },
  ]);
  has(bad.errors, "coach-assigned and cannot be changed");
  has(bad.errors, "not one of the current blocks");
  has(bad.errors, "more than once");
  has(bad.errors, "add needs a block");
});

Deno.test("newIssues ignores problems that already existed", () => {
  const messy = [...current, { ...blk(1, "19:00", 30, "Review"), id: "own4", locked: false }];
  const before = validateSchedule(messy, ctx);
  assert(before.length > 0);
  const after = applyChanges(messy, [
    { action: "add", block_id: null, after: blk(5, "18:00", 60, "Mechanics"), reason: "", guideline_ids: [] },
  ]);
  assertEquals(newIssues(validateSchedule(after.blocks, ctx), before), []);
  const worse = applyChanges(messy, [
    { action: "add", block_id: null, after: blk(3, "18:30", 30, "Review"), reason: "", guideline_ids: [] },
  ]);
  has(newIssues(validateSchedule(worse.blocks, ctx), before).map((i) => i.message), "coach-assigned");
});

Deno.test("parseAnswers accepts valid answers and normalizes problem areas", () => {
  const r = parseAnswers({
    ...answers,
    problem_areas: ["none", "eyes"],
    busy_windows: [{ weekday: 2, start: "20:00", end: "24:00" }],
  });
  assertEquals(r.errors, []);
  assertEquals(r.answers!.problem_areas, ["eyes"]);
  assertEquals(parseAnswers(answers).answers, answers);
});

Deno.test("parseAnswers reports every invalid field", () => {
  const r = parseAnswers({
    ...answers,
    competitive_level: "god",
    available_minutes_per_day: [60, 60],
    busy_windows: [{ weekday: 1, start: "15:00", end: "09:00" }],
    sleep: { bed: "23:00", wake: "23:00" },
    upcoming_event_date: "2026-02-30",
    goal: "",
  });
  assertEquals(r.answers, null);
  for (
    const f of [
      "competitive_level",
      "available_minutes_per_day",
      "busy_windows[0]",
      "sleep",
      "upcoming_event_date",
      "goal",
    ]
  ) {
    has(r.errors, f);
  }
  assertEquals(parseAnswers(null).errors, ["answers must be an object"]);
});
