// Data access for the AI scheduling functions (service role; callers must authorize first).

import type { Profile } from "./auth.ts";
import { addDays } from "./dates.ts";
import { GUIDELINES } from "./guidelines.ts";
import { dbError, HttpError, must } from "./http.ts";
import { LlmError } from "./llm.ts";
import { type OnboardingAnswers, parseAnswers } from "./onboarding.ts";
import type { PlannerProfile } from "./prompts.ts";
import { buildWeeklyReview, type ReviewInput, type WeeklyReview } from "./review.ts";
import type { CurrentBlock } from "./schedule.ts";
import { loadQuestDays, STREAK_LOOKBACK_DAYS, toDayStats } from "./stats.ts";
import { admin } from "./supabase.ts";

export const DAILY_GENERATION_LIMIT = 5;

export function plannerProfile(p: Profile): PlannerProfile {
  return {
    daily_screen_cap_min: p.daily_screen_cap_min,
    break_every_min: p.break_every_min,
    break_len_min: p.break_len_min,
  };
}

// Every stored proposal (including failed generations) counts, so retries can't bypass the limit.
export async function enforceRateLimit(userId: string): Promise<void> {
  const since = new Date(Date.now() - 24 * 3600_000).toISOString();
  const { count, error } = await admin.from("schedule_proposals").select("id", { count: "exact", head: true })
    .eq("user_id", userId).gte("created_at", since);
  if (error) throw dbError(error);
  if ((count ?? 0) >= DAILY_GENERATION_LIMIT) {
    throw new HttpError(429, "rate_limited", `At most ${DAILY_GENERATION_LIMIT} schedule generations per 24 hours`, {
      limit: DAILY_GENERATION_LIMIT,
    });
  }
}

export async function loadAnswers(userId: string): Promise<OnboardingAnswers | null> {
  const row = must(await admin.from("onboarding_answers").select("answers").eq("user_id", userId).maybeSingle());
  return row ? parseAnswers(row.answers).answers : null;
}

// Active blocks (own + coach-assigned) with HH:MM start times.
export async function loadCurrentBlocks(userId: string): Promise<CurrentBlock[]> {
  const rows = must(
    await admin.from("schedule_blocks").select("id,title,category,weekday,start_time,duration_min,assigned_by")
      .eq("user_id", userId).eq("active", true).order("weekday").order("start_time"),
  ) as (CurrentBlock & { assigned_by: string | null })[];
  return rows.map(({ assigned_by, ...b }) => ({
    ...b,
    start_time: b.start_time.slice(0, 5),
    locked: assigned_by !== null,
  }));
}

export function citedGuidelines(ids: string[]) {
  const set = new Set(ids);
  return GUIDELINES.filter((g) => set.has(g.id));
}

// Supersedes the user's pending proposal (one pending per user) and stores the new one.
export async function storePending(
  row: Record<string, unknown> & { user_id: string },
): Promise<{ id: string; created_at: string }> {
  must(
    await admin.from("schedule_proposals").update({ status: "superseded", decided_at: new Date().toISOString() })
      .eq("user_id", row.user_id).eq("status", "pending"),
  );
  return must(
    await admin.from("schedule_proposals").insert({ ...row, status: "pending" }).select("id,created_at").single(),
  )!;
}

// Records a failed generation (pilot data + rate limiting) and maps it to an HTTP error.
export async function failGeneration(
  e: LlmError,
  row: { user_id: string; kind: string; input_snapshot: unknown; week_start?: string },
): Promise<never> {
  const { error } = await admin.from("schedule_proposals").insert({
    ...row,
    status: "failed",
    error: { code: e.code, message: e.message, ...(e.details ?? {}) },
  });
  if (error) console.error(error);
  throw new HttpError(e.code === "llm_unavailable" ? 503 : 502, e.code, e.message, e.details);
}

export async function loadWeeklyReview(p: Profile, weekStart: string, today: string): Promise<WeeklyReview> {
  const end = addDays(weekStart, 6);
  const prev = addDays(weekStart, -7);
  const [quests, acks, sleep, checkins, days] = await Promise.all([
    admin.from("quest_instances").select("id,block_id,title,category,local_date,starts_at,ends_at,status,skip_reason")
      .eq("user_id", p.id).gte("local_date", addDays(weekStart, -21)).lte("local_date", end).order("starts_at").then(
        must,
      ),
    admin.from("xp_events").select("quest_id").eq("user_id", p.id).eq("kind", "break")
      .gte("local_date", prev).lte("local_date", end).then(must),
    admin.from("sleep_logs").select("local_date,bed_at,wake_at,quality").eq("user_id", p.id)
      .gte("local_date", prev).lte("local_date", end).then(must),
    admin.from("weekly_checkins").select("week_start,fatigue,soreness,soreness_areas,satisfaction").eq("user_id", p.id)
      .in("week_start", [prev, weekStart]).then(must),
    loadQuestDays(p.id, addDays(end, -STREAK_LOOKBACK_DAYS), end),
  ]);
  const ids = (quests as { id: string }[]).map((q) => q.id);
  const feedback = ids.length
    ? must(await admin.from("quest_feedback").select("quest_id,effort,energy,performance").in("quest_id", ids))
    : [];

  return buildWeeklyReview({
    week_start: weekStart,
    timezone: p.timezone,
    break_every_min: p.break_every_min,
    as_of: today,
    quests,
    feedback,
    break_acks: acks,
    sleep,
    checkins,
    day_stats: toDayStats(days),
  } as ReviewInput);
}
