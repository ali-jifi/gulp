import { assert, assertEquals, assertRejects } from "jsr:@std/assert@1";
import { type ChatFn, type ChatMessage, LlmError } from "./llm.ts";
import {
  checkChanges,
  generateAdaptation,
  generateInitial,
  parseAdaptiveOutput,
  noDashes,
  parseInitialOutput,
} from "./planner.ts";
import { ADAPTIVE_FORMAT, INITIAL_FORMAT } from "./prompts.ts";
import { buildWeeklyReview } from "./review.ts";
import type { CurrentBlock } from "./schedule.ts";
import { answers } from "./test_fixtures.ts";

const profile = { daily_screen_cap_min: 240, break_every_min: 60, break_len_min: 10 };
const g = (weekday: number, start_time: string, duration_min: number, category: string, ids = ["who_aerobic"]) => ({
  title: `${category} block`,
  category,
  weekday,
  start_time,
  duration_min,
  rationale: "Because.",
  guideline_ids: ids,
});
const validWeek = {
  summary: "A balanced week.",
  blocks: [
    g(1, "18:00", 90, "Game"),
    g(1, "16:00", 45, "Physical"),
    g(7, "11:00", 30, "Recovery", ["recovery_balance", "made_up"]),
  ],
};

function mockChat(replies: string[]): { chat: ChatFn; calls: ChatMessage[][]; formats: string[] } {
  const calls: ChatMessage[][] = [];
  const formats: string[] = [];
  const chat: ChatFn = (messages, format) => {
    calls.push([...messages]);
    formats.push(format.name);
    return Promise.resolve({ content: replies[calls.length - 1] ?? "", model: "test-model" });
  };
  return { chat, calls, formats };
}

Deno.test("parseInitialOutput strips unknown guideline ids, clips text and tolerates code fences", () => {
  const long = "x".repeat(500);
  const out = parseInitialOutput(
    "```json\n" + JSON.stringify({
      ...validWeek,
      blocks: [{ ...validWeek.blocks[2], rationale: long }],
    }) + "\n```",
  );
  assertEquals(out.errors, []);
  assertEquals(out.blocks[0].guideline_ids, ["recovery_balance"]);
  assertEquals(out.blocks[0].rationale.length, 300);
  assertEquals(parseInitialOutput("not json").errors.length, 1);
  assertEquals(parseInitialOutput(JSON.stringify({ summary: "x", blocks: [{ title: 1 }] })).errors.length, 1);
});

Deno.test("parseAdaptiveOutput normalizes block_id/after per action", () => {
  const out = parseAdaptiveOutput(JSON.stringify({
    summary: "ok",
    changes: [
      { action: "add", block_id: "ignored", after: g(2, "07:00", 30, "Physical"), reason: "r", guideline_ids: [] },
      { action: "remove", block_id: "b1", after: g(2, "07:00", 30, "Physical"), reason: "r", guideline_ids: ["nope"] },
      { action: "explode", block_id: "b1", after: null, reason: "r", guideline_ids: [] },
    ],
  }));
  assertEquals(out.changes.length, 2);
  assertEquals(out.changes[0].block_id, null);
  assertEquals(out.changes[1].after, null);
  assertEquals(out.changes[1].guideline_ids, []);
  assertEquals(out.errors, ["changes[2].action must be add, remove or modify"]);
});

Deno.test("generateInitial returns a valid first answer", async () => {
  const m = mockChat([JSON.stringify(validWeek)]);
  const r = await generateInitial({ answers, profile, today: "2026-11-18", locked: [] }, m.chat);
  assertEquals(m.calls.length, 1);
  assertEquals(m.formats, [INITIAL_FORMAT.name]);
  assertEquals(r.blocks.length, 3);
  assertEquals(r.model, "test-model");
  assertEquals(r.summary, "A balanced week.");
  const sys = m.calls[0][0].content;
  assert(sys.includes("who_aerobic") && sys.includes("240"), "system prompt has guidelines and the screen cap");
  assert(!m.calls[0][1].content.includes("display_name"));
});

Deno.test("generateInitial re-prompts once with the validation errors", async () => {
  const bad = { ...validWeek, blocks: [...validWeek.blocks, g(1, "06:00", 30, "Physical")] }; // overlaps sleep
  const m = mockChat([JSON.stringify(bad), JSON.stringify(validWeek)]);
  const r = await generateInitial({ answers, profile, today: "2026-11-18", locked: [] }, m.chat);
  assertEquals(r.blocks.length, 3);
  assertEquals(m.calls.length, 2);
  const retry = m.calls[1];
  assertEquals(retry.map((x) => x.role), ["system", "user", "assistant", "user"]);
  assert(retry[3].content.includes("overlaps sleep"));
});

Deno.test("generateInitial fails with llm_invalid_output after two invalid answers", async () => {
  const m = mockChat(["nope", JSON.stringify({ summary: "x", blocks: [g(1, "18:00", 90, "Game")] })]);
  const e = await assertRejects(
    () => generateInitial({ answers, profile, today: "2026-11-18", locked: [] }, m.chat),
    LlmError,
  );
  assertEquals(e.code, "llm_invalid_output");
  assert((e.details!.errors as string[]).some((x) => x.includes("Recovery")));
  assertEquals(m.calls.length, 2);
});

Deno.test("generateInitial respects locked coach blocks", async () => {
  const locked: CurrentBlock[] = [{
    id: "c",
    locked: true,
    title: "Scrims",
    category: "Game",
    weekday: 1,
    start_time: "18:30",
    duration_min: 60,
  }];
  const m = mockChat([JSON.stringify(validWeek), JSON.stringify(validWeek)]);
  const e = await assertRejects(
    () => generateInitial({ answers, profile, today: "2026-11-18", locked }, m.chat),
    LlmError,
  );
  assert((e.details!.errors as string[]).some((x) => x.includes("coach-assigned")));
  assert(m.calls[0][1].content.includes("Scrims"));
});

const current: CurrentBlock[] = [
  { id: "own1", locked: false, title: "Ranked", category: "Game", weekday: 1, start_time: "18:00", duration_min: 90 },
  { id: "own2", locked: false, title: "Gym", category: "Physical", weekday: 1, start_time: "16:00", duration_min: 45 },
  {
    id: "own3",
    locked: false,
    title: "Stretch",
    category: "Recovery",
    weekday: 7,
    start_time: "11:00",
    duration_min: 30,
  },
  { id: "coach1", locked: true, title: "Scrims", category: "Game", weekday: 3, start_time: "18:00", duration_min: 120 },
];
const review = buildWeeklyReview({
  week_start: "2026-11-09",
  timezone: "UTC",
  break_every_min: 60,
  as_of: "2026-11-18",
  quests: [],
  feedback: [],
  break_acks: [],
  sleep: [],
  checkins: [],
  day_stats: [],
});
const ctx = { answers, daily_screen_cap_min: 240 };

Deno.test("checkChanges rejects locked edits and new violations, allows good changes", () => {
  const blk = (weekday: number, start_time: string, duration_min: number, category: "Game" | "Physical") => ({
    title: "x",
    category,
    weekday,
    start_time,
    duration_min,
  });
  const ok = [{
    action: "modify" as const,
    block_id: "own1",
    after: blk(2, "18:00", 60, "Game"),
    reason: "",
    guideline_ids: [],
  }];
  assertEquals(checkChanges(ok, current, ctx), []);
  const locked = [{ action: "remove" as const, block_id: "coach1", after: null, reason: "", guideline_ids: [] }];
  assert(checkChanges(locked, current, ctx)[0].includes("coach-assigned"));
  const overlap = [{
    action: "add" as const,
    block_id: null,
    after: blk(3, "19:00", 30, "Physical"),
    reason: "",
    guideline_ids: [],
  }];
  assert(checkChanges(overlap, current, ctx)[0].includes("coach-assigned"));
  const dropRecovery = [{ action: "remove" as const, block_id: "own3", after: null, reason: "", guideline_ids: [] }];
  assert(checkChanges(dropRecovery, current, ctx)[0].includes("Recovery"));
});

Deno.test("generateAdaptation re-prompts when a coach block is touched and fills before", async () => {
  const touchCoach = {
    summary: "s",
    changes: [{
      action: "remove",
      block_id: "coach1",
      after: null,
      reason: "too much",
      guideline_ids: ["recovery_balance"],
    }],
  };
  const good = {
    summary: "Good week; small tweak.",
    changes: [{
      action: "modify",
      block_id: "own1",
      after: { title: "Ranked", category: "Game", weekday: 1, start_time: "19:00", duration_min: 60 },
      reason: "Shorter session.",
      guideline_ids: ["deliberate_practice", "invented"],
    }],
  };
  const m = mockChat([JSON.stringify(touchCoach), JSON.stringify(good)]);
  const r = await generateAdaptation({ answers, profile, today: "2026-11-18", current, review }, m.chat);
  assertEquals(m.formats, [ADAPTIVE_FORMAT.name, ADAPTIVE_FORMAT.name]);
  assert(m.calls[1][3].content.includes("coach-assigned"));
  assertEquals(r.changes.length, 1);
  assertEquals(r.changes[0].guideline_ids, ["deliberate_practice"]);
  assertEquals(r.changes[0].before, {
    id: "own1",
    title: "Ranked",
    category: "Game",
    weekday: 1,
    start_time: "18:00",
    duration_min: 90,
  });
  assert(m.calls[0][1].content.includes('"locked":true'));
});

Deno.test("noDashes turns em/en dashes into a colon in titles and a comma in prose", () => {
  assertEquals(noDashes("Physical \u2013 Long Aerobic Run", ": "), "Physical: Long Aerobic Run");
  assertEquals(noDashes("Rest well \u2014 it helps recovery"), "Rest well, it helps recovery");
  assertEquals(noDashes("Decision-making review", ": "), "Decision-making review");
});
