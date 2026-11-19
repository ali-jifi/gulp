// Pure validators for generated/adapted weekly schedules. Never trust LLM output: everything is checked here.

import type { OnboardingAnswers } from "./onboarding.ts";
import type { Category } from "./xp.ts";

export const CATEGORIES: readonly Category[] = ["Game", "Mechanics", "Review", "Physical", "Recovery"];
export const SCREEN_CATEGORIES: readonly Category[] = ["Game", "Mechanics", "Review"];
export const WIND_DOWN_MIN = 30; // screen blocks must end this long before bedtime
export const MAX_OWN_BLOCKS = 35;
export const GRANULARITY_MIN = 15;
const DAY_NAMES = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

export interface PlanBlock {
  title: string;
  category: Category;
  weekday: number;
  start_time: string; // HH:MM local
  duration_min: number;
}

export interface CurrentBlock extends PlanBlock {
  id: string;
  locked: boolean; // coach-assigned: may never be changed
}

export type CheckedBlock = PlanBlock & { id?: string; locked?: boolean };

export interface ScheduleContext {
  answers: OnboardingAnswers;
  daily_screen_cap_min: number;
}

// `key` identifies the violation independent of its numbers so pre-existing problems can be filtered out.
export interface Issue {
  key: string;
  message: string;
}

export interface Change {
  action: "add" | "remove" | "modify";
  block_id: string | null;
  after: PlanBlock | null;
  reason: string;
  guideline_ids: string[];
}

export function parseHm(s: string, allow24 = false): number | null {
  const m = /^(\d{2}):(\d{2})(?::00)?$/.exec(s);
  if (!m) return null;
  const h = Number(m[1]), min = Number(m[2]);
  if (min > 59) return null;
  if (allow24 && h === 24 && min === 0) return 1440;
  return h > 23 ? null : h * 60 + min;
}

export function fmtHm(min: number): string {
  return `${String(Math.floor(min / 60)).padStart(2, "0")}:${String(min % 60).padStart(2, "0")}`;
}

type Interval = [number, number];

// A daily interval from `from` to `to` (minutes, may wrap past midnight) as same-day pieces.
function dailyPieces(from: number, to: number): Interval[] {
  from = ((from % 1440) + 1440) % 1440;
  to = ((to % 1440) + 1440) % 1440;
  if (from < to) return [[from, to]];
  return [[from, 1440], [0, to]].filter(([a, b]) => b > a) as Interval[];
}

export function sleepPieces(answers: OnboardingAnswers, windDown = 0): Interval[] {
  return dailyPieces(parseHm(answers.sleep.bed)! - windDown, parseHm(answers.sleep.wake)!);
}

const overlaps = (a: Interval, b: Interval) => a[0] < b[1] && b[0] < a[1];

export function label(b: PlanBlock): string {
  return `${
    DAY_NAMES[b.weekday - 1] ?? `day ${b.weekday}`
  } ${b.start_time} "${b.title}" (${b.category}, ${b.duration_min} min)`;
}

function span(b: PlanBlock): Interval {
  const s = parseHm(b.start_time)!;
  return [s, s + b.duration_min];
}

export function checkBlockFields(b: PlanBlock): string[] {
  const errors: string[] = [];
  if (typeof b.title !== "string" || b.title.trim().length < 1 || b.title.trim().length > 80) {
    errors.push("title must be 1-80 characters");
  }
  if (!CATEGORIES.includes(b.category)) errors.push(`category must be one of ${CATEGORIES.join(", ")}`);
  if (!Number.isInteger(b.weekday) || b.weekday < 1 || b.weekday > 7) errors.push("weekday must be 1..7 (1 = Monday)");
  const start = typeof b.start_time === "string" ? parseHm(b.start_time) : null;
  if (start === null) errors.push("start_time must be HH:MM");
  else if (start % GRANULARITY_MIN) errors.push("start_time must be on a 15-minute boundary");
  if (!Number.isInteger(b.duration_min) || b.duration_min < 15 || b.duration_min > 240) {
    errors.push("duration_min must be 15..240");
  } else if (b.duration_min % GRANULARITY_MIN) errors.push("duration_min must be a multiple of 15");
  if (start !== null && Number.isInteger(b.duration_min) && start + b.duration_min > 1440) {
    errors.push("block must end by midnight");
  }
  return errors;
}

// Validates the whole week: own (unlocked) blocks plus coach-locked blocks, which are only used as constraints.
export function validateSchedule(blocks: CheckedBlock[], ctx: ScheduleContext): Issue[] {
  const issues: Issue[] = [];
  const add = (key: string, message: string) => issues.push({ key, message });
  const { answers } = ctx;

  const own: CheckedBlock[] = [];
  for (const b of blocks) {
    if (b.locked) continue;
    const errs = checkBlockFields(b);
    if (errs.length) errs.forEach((e) => add(`field:${label(b)}:${e}`, `${label(b)}: ${e}`));
    else own.push(b);
  }
  const locked = blocks.filter((b) => b.locked && parseHm(b.start_time) !== null);
  if (own.length > MAX_OWN_BLOCKS) add("too_many", `At most ${MAX_OWN_BLOCKS} blocks per week (got ${own.length})`);

  const sleep = sleepPieces(answers);
  const screenSleep = sleepPieces(answers, WIND_DOWN_MIN);
  for (const b of own) {
    const s = span(b);
    const isScreen = SCREEN_CATEGORIES.includes(b.category);
    if ((isScreen ? screenSleep : sleep).some((p) => overlaps(s, p))) {
      add(
        `sleep:${label(b)}`,
        isScreen
          ? `${
            label(b)
          } overlaps sleep (${answers.sleep.bed}-${answers.sleep.wake}) or the ${WIND_DOWN_MIN}-minute screen-free wind-down before bed`
          : `${label(b)} overlaps sleep (${answers.sleep.bed}-${answers.sleep.wake})`,
      );
    }
    for (const w of answers.busy_windows) {
      if (w.weekday === b.weekday && overlaps(s, [parseHm(w.start)!, parseHm(w.end, true)!])) {
        add(`busy:${label(b)}:${w.start}`, `${label(b)} overlaps a busy window ${w.start}-${w.end}`);
      }
    }
  }

  const all = [...own, ...locked];
  for (let i = 0; i < all.length; i++) {
    for (let j = i + 1; j < all.length; j++) {
      const a = all[i], b = all[j];
      if (a.locked && b.locked) continue;
      if (a.weekday === b.weekday && overlaps(span(a), span(b))) {
        const who = a.locked || b.locked ? " (coach-assigned block, cannot move)" : "";
        add(`overlap:${label(a)}:${label(b)}`, `${label(a)} overlaps ${label(b)}${who}`);
      }
    }
  }

  for (let wd = 1; wd <= 7; wd++) {
    const day = DAY_NAMES[wd - 1];
    const screen = all.filter((b) => b.weekday === wd && SCREEN_CATEGORIES.includes(b.category))
      .reduce((s, b) => s + b.duration_min, 0);
    if (screen > ctx.daily_screen_cap_min) {
      add(
        `screen_cap:${wd}`,
        `${day}: ${screen} min of Game+Mechanics+Review exceeds the daily screen cap of ${ctx.daily_screen_cap_min} min`,
      );
    }
    const lockedMin = locked.filter((b) => b.weekday === wd).reduce((s, b) => s + b.duration_min, 0);
    const budget = Math.max(0, answers.available_minutes_per_day[wd - 1] - lockedMin);
    const used = own.filter((b) => b.weekday === wd).reduce((s, b) => s + b.duration_min, 0);
    if (used > budget) {
      add(`available:${wd}`, `${day}: ${used} min scheduled but only ${budget} min available`);
    }
  }

  for (const cat of ["Physical", "Recovery"] as const) {
    if (!all.some((b) => b.category === cat)) add(`missing:${cat}`, `The week must include at least one ${cat} block`);
  }
  return issues;
}

// Issues in `after` that were not already present in `before` (adaptations must not add violations).
export function newIssues(after: Issue[], before: Issue[]): Issue[] {
  const old = new Set(before.map((i) => i.key));
  return after.filter((i) => !old.has(i.key));
}

// Applies adaptive changes to the current week. Coach-locked blocks can never be targeted.
export function applyChanges(current: CurrentBlock[], changes: Change[]): { blocks: CheckedBlock[]; errors: string[] } {
  const errors: string[] = [];
  const byId = new Map(current.map((b) => [b.id, b]));
  const touched = new Set<string>();
  const replaced = new Map<string, PlanBlock | null>();
  const added: PlanBlock[] = [];

  changes.forEach((c, i) => {
    const where = `changes[${i}]`;
    if (c.action === "add") {
      if (!c.after) errors.push(`${where}: add needs a block`);
      else added.push(c.after);
      return;
    }
    if (c.action !== "remove" && c.action !== "modify") {
      errors.push(`${where}: action must be add, remove or modify`);
      return;
    }
    const target = c.block_id ? byId.get(c.block_id) : undefined;
    if (!target) {
      errors.push(`${where}: block_id ${c.block_id ?? "null"} is not one of the current blocks`);
      return;
    }
    if (target.locked) {
      errors.push(`${where}: ${label(target)} is coach-assigned and cannot be changed`);
      return;
    }
    if (touched.has(target.id)) {
      errors.push(`${where}: block ${target.id} is changed more than once`);
      return;
    }
    touched.add(target.id);
    if (c.action === "modify" && !c.after) errors.push(`${where}: modify needs the new block`);
    replaced.set(target.id, c.action === "modify" ? c.after : null);
  });

  const blocks: CheckedBlock[] = [];
  for (const b of current) {
    if (!replaced.has(b.id)) blocks.push(b);
    else if (replaced.get(b.id)) blocks.push({ ...replaced.get(b.id)!, id: b.id });
  }
  return { blocks: [...blocks, ...added], errors };
}
