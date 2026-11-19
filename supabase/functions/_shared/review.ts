// Deterministic weekly review: stats and rule-based flags (pure; unit-tested in review_test.ts).

import { addDays } from "./dates.ts";
import { CATEGORIES, SCREEN_CATEGORIES } from "./schedule.ts";
import { type Category, computeStreak, type DayStat, maxBreaksForBlock } from "./xp.ts";

export const SKIP_REASONS = ["sick", "school", "rest", "other"] as const;
export const SLEEP_TARGET_MIN = 420;

export interface ReviewQuest {
  id: string;
  block_id: string | null;
  title: string;
  category: Category;
  local_date: string;
  starts_at: string;
  ends_at: string;
  status: "scheduled" | "completed" | "skipped" | "missed";
  skip_reason: string | null;
}

export interface ReviewFeedback {
  quest_id: string;
  effort: "too_easy" | "just_right" | "too_hard";
  energy: number;
  performance: number | null;
}

export interface ReviewSleep {
  local_date: string;
  bed_at: string;
  wake_at: string;
  quality: number | null;
}

export interface ReviewCheckin {
  week_start: string;
  fatigue: number;
  soreness: number;
  soreness_areas: string[];
  satisfaction: number;
}

export interface ReviewInput {
  week_start: string;
  timezone: string;
  break_every_min: number;
  as_of: string; // caller's local today
  quests: ReviewQuest[]; // should cover week_start - 21 days .. week end (history for the "last 3" flags)
  feedback: ReviewFeedback[];
  break_acks: { quest_id: string | null }[];
  sleep: ReviewSleep[];
  checkins: ReviewCheckin[];
  day_stats: DayStat[];
}

export interface WeekStats {
  completion: {
    total: number;
    completed: number;
    skipped: number;
    missed: number;
    scheduled: number;
    rate: number | null;
  };
  by_category: {
    category: Category;
    total: number;
    completed: number;
    rate: number | null;
    planned_min: number;
    completed_min: number;
  }[];
  screen_min_completed: number;
  break_ack: { expected: number; acknowledged: number; rate: number | null };
  feedback: {
    count: number;
    avg_energy: number | null;
    avg_performance: number | null;
    effort: { too_easy: number; just_right: number; too_hard: number };
  };
  sleep: { nights: number; avg_duration_min: number | null; avg_quality: number | null };
  checkin: Omit<ReviewCheckin, "week_start"> | null;
}

export type FlagCode = "burnout_risk" | "block_too_hard_or_badly_timed" | "block_too_easy" | "low_recovery";

export interface Flag {
  code: FlagCode;
  detail: string;
  block_id?: string;
  title?: string;
}

export interface WeeklyReview extends WeekStats {
  week_start: string;
  week_end: string;
  most_skipped_blocks: { block_id: string; title: string; category: Category; skipped: number; missed: number }[];
  skips_by_time_of_day: { morning: number; afternoon: number; evening: number; night: number };
  skip_reasons: Record<typeof SKIP_REASONS[number], number>;
  streak_days: number;
  deltas: {
    completion_rate: number | null;
    screen_min_completed: number | null;
    avg_energy: number | null;
    avg_sleep_min: number | null;
    fatigue: number | null;
    soreness: number | null;
    satisfaction: number | null;
  };
  flags: Flag[];
}

const pct = (n: number, d: number) => (d === 0 ? null : Math.round((n / d) * 100));
const round1 = (n: number) => Math.round(n * 10) / 10;
const avg = (xs: number[]) => (xs.length ? round1(xs.reduce((s, x) => s + x, 0) / xs.length) : null);
const minutes = (q: ReviewQuest) => Math.round((Date.parse(q.ends_at) - Date.parse(q.starts_at)) / 60000);
const delta = (a: number | null, b: number | null) => (a === null || b === null ? null : round1(a - b));
const inWeek = (date: string, start: string) => date >= start && date <= addDays(start, 6);

export function timeOfDay(iso: string, timeZone: string): "morning" | "afternoon" | "evening" | "night" {
  const h = Number(
    new Intl.DateTimeFormat("en-GB", { timeZone, hour: "2-digit", hourCycle: "h23" }).format(new Date(iso)),
  );
  if (h >= 5 && h < 12) return "morning";
  if (h >= 12 && h < 17) return "afternoon";
  if (h >= 17 && h < 22) return "evening";
  return "night";
}

export function weekStats(input: ReviewInput, weekStart: string): WeekStats {
  const quests = input.quests.filter((q) => inWeek(q.local_date, weekStart));
  const count = (s: ReviewQuest["status"]) => quests.filter((q) => q.status === s).length;
  const completed = count("completed");

  const by_category = CATEGORIES.map((category) => {
    const qs = quests.filter((q) => q.category === category);
    const done = qs.filter((q) => q.status === "completed");
    return {
      category,
      total: qs.length,
      completed: done.length,
      rate: pct(done.length, qs.length),
      planned_min: qs.reduce((s, q) => s + minutes(q), 0),
      completed_min: done.reduce((s, q) => s + minutes(q), 0),
    };
  });

  const play = quests.filter((q) => q.status === "completed" && (q.category === "Game" || q.category === "Mechanics"));
  const expected = play.reduce((s, q) => s + maxBreaksForBlock(minutes(q), input.break_every_min), 0);
  const playIds = new Set(play.map((q) => q.id));
  const acknowledged = Math.min(expected, input.break_acks.filter((a) => a.quest_id && playIds.has(a.quest_id)).length);

  const ids = new Set(quests.map((q) => q.id));
  const fb = input.feedback.filter((f) => ids.has(f.quest_id));
  const effort = { too_easy: 0, just_right: 0, too_hard: 0 };
  fb.forEach((f) => effort[f.effort]++);

  const nights = input.sleep.filter((s) => inWeek(s.local_date, weekStart));
  const ci = input.checkins.find((c) => c.week_start === weekStart);

  return {
    completion: {
      total: quests.length,
      completed,
      skipped: count("skipped"),
      missed: count("missed"),
      scheduled: count("scheduled"),
      rate: pct(completed, quests.length),
    },
    by_category,
    screen_min_completed: by_category.filter((c) => SCREEN_CATEGORIES.includes(c.category))
      .reduce((s, c) => s + c.completed_min, 0),
    break_ack: { expected, acknowledged, rate: pct(acknowledged, expected) },
    feedback: {
      count: fb.length,
      avg_energy: avg(fb.map((f) => f.energy)),
      avg_performance: avg(fb.flatMap((f) => (f.performance === null ? [] : [f.performance]))),
      effort,
    },
    sleep: {
      nights: nights.length,
      avg_duration_min: avg(nights.map((s) => (Date.parse(s.wake_at) - Date.parse(s.bed_at)) / 60000)),
      avg_quality: avg(nights.flatMap((s) => (s.quality === null ? [] : [s.quality]))),
    },
    checkin: ci
      ? { fatigue: ci.fatigue, soreness: ci.soreness, soreness_areas: ci.soreness_areas, satisfaction: ci.satisfaction }
      : null,
  };
}

export function buildWeeklyReview(input: ReviewInput): WeeklyReview {
  const start = input.week_start;
  const end = addDays(start, 6);
  const cur = weekStats(input, start);
  const prev = weekStats(input, addDays(start, -7));
  const week = input.quests.filter((q) => inWeek(q.local_date, start));
  const notDone = week.filter((q) => q.status === "skipped" || q.status === "missed");

  const perBlock = new Map<
    string,
    { block_id: string; title: string; category: Category; skipped: number; missed: number }
  >();
  for (const q of notDone) {
    if (!q.block_id) continue;
    const e = perBlock.get(q.block_id) ??
      { block_id: q.block_id, title: q.title, category: q.category, skipped: 0, missed: 0 };
    if (q.status === "skipped") e.skipped++;
    else e.missed++;
    perBlock.set(q.block_id, e);
  }
  const most_skipped_blocks = [...perBlock.values()]
    .sort((a, b) => b.skipped + b.missed - (a.skipped + a.missed) || a.title.localeCompare(b.title)).slice(0, 5);

  const skips_by_time_of_day = { morning: 0, afternoon: 0, evening: 0, night: 0 };
  notDone.forEach((q) => skips_by_time_of_day[timeOfDay(q.starts_at, input.timezone)]++);
  const skip_reasons = { sick: 0, school: 0, rest: 0, other: 0 };
  week.forEach((q) => {
    if (q.status === "skipped" && q.skip_reason && q.skip_reason in skip_reasons) {
      skip_reasons[q.skip_reason as keyof typeof skip_reasons]++;
    }
  });

  const deltas = {
    completion_rate: delta(cur.completion.rate, prev.completion.rate),
    screen_min_completed: prev.completion.total ? cur.screen_min_completed - prev.screen_min_completed : null,
    avg_energy: delta(cur.feedback.avg_energy, prev.feedback.avg_energy),
    avg_sleep_min: delta(cur.sleep.avg_duration_min, prev.sleep.avg_duration_min),
    fatigue: delta(cur.checkin?.fatigue ?? null, prev.checkin?.fatigue ?? null),
    soreness: delta(cur.checkin?.soreness ?? null, prev.checkin?.soreness ?? null),
    satisfaction: delta(cur.checkin?.satisfaction ?? null, prev.checkin?.satisfaction ?? null),
  };

  return {
    week_start: start,
    week_end: end,
    ...cur,
    most_skipped_blocks,
    skips_by_time_of_day,
    skip_reasons,
    streak_days: computeStreak(input.day_stats, input.as_of < end ? input.as_of : end),
    deltas,
    flags: computeFlags(input, cur, prev, deltas),
  };
}

function computeFlags(input: ReviewInput, cur: WeekStats, prev: WeekStats, deltas: WeeklyReview["deltas"]): Flag[] {
  const flags: Flag[] = [];
  const start = input.week_start;
  const end = addDays(start, 6);

  const reasons: string[] = [];
  const rising = prev.completion.total > 0 && cur.screen_min_completed >= prev.screen_min_completed * 1.1 &&
    cur.screen_min_completed - prev.screen_min_completed >= 30;
  if (rising && deltas.avg_energy !== null && deltas.avg_energy <= -0.5) {
    reasons.push("screen time rose while energy fell");
  }
  if (rising && deltas.avg_sleep_min !== null && deltas.avg_sleep_min <= -30) {
    reasons.push("screen time rose while sleep fell");
  }
  if (cur.checkin && cur.checkin.fatigue >= 4) reasons.push(`fatigue ${cur.checkin.fatigue}/5`);
  if (cur.checkin && cur.checkin.soreness >= 4) reasons.push(`soreness ${cur.checkin.soreness}/5`);
  if (reasons.length) flags.push({ code: "burnout_risk", detail: reasons.join("; ") });

  // Per block: its last 3 finished occurrences up to the end of the reviewed week.
  const fb = new Map(input.feedback.map((f) => [f.quest_id, f]));
  const blockIds = new Set(
    input.quests.filter((q) => q.block_id && inWeek(q.local_date, start)).map((q) => q.block_id!),
  );
  for (const id of blockIds) {
    const last3 = input.quests
      .filter((q) => q.block_id === id && q.status !== "scheduled" && q.local_date <= end)
      .sort((a, b) => b.starts_at.localeCompare(a.starts_at))
      .slice(0, 3);
    const notDone = last3.filter((q) => q.status === "skipped" || q.status === "missed").length;
    const easy = last3.filter((q) => q.status === "completed" && fb.get(q.id)?.effort === "too_easy").length;
    const title = last3[0]?.title;
    if (notDone >= 2) {
      flags.push({
        code: "block_too_hard_or_badly_timed",
        block_id: id,
        title,
        detail: `skipped or missed ${notDone} of the last ${last3.length} times`,
      });
    }
    if (easy >= 2) {
      flags.push({
        code: "block_too_easy",
        block_id: id,
        title,
        detail: `rated too easy ${easy} of the last ${last3.length} times`,
      });
    }
  }

  const low: string[] = [];
  if (cur.sleep.nights >= 3 && cur.sleep.avg_duration_min !== null && cur.sleep.avg_duration_min < SLEEP_TARGET_MIN) {
    low.push(`average sleep ${Math.round(cur.sleep.avg_duration_min)} min (< 7 h)`);
  }
  const recovery = cur.by_category.find((c) => c.category === "Recovery")!;
  if (recovery.total >= 2 && recovery.rate !== null && recovery.rate < 50) {
    low.push(`Recovery completion ${recovery.rate}%`);
  }
  if (cur.break_ack.expected >= 2 && cur.break_ack.rate !== null && cur.break_ack.rate < 50) {
    low.push(`break acknowledgement ${cur.break_ack.rate}%`);
  }
  if (low.length) flags.push({ code: "low_recovery", detail: low.join("; ") });

  return flags;
}
