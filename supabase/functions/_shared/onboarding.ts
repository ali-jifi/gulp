// Onboarding questionnaire: type and validation (pure).

import { isIsoDate } from "./dates.ts";
import { parseHm } from "./schedule.ts";

export const ANSWERS_VERSION = 1;

export const COMPETITIVE_LEVELS = ["casual", "ranked", "collegiate", "semi_pro", "pro"] as const;
export const PREFERRED_TIMES = ["morning", "afternoon", "evening", "night"] as const;
export const ACTIVITY_LEVELS = ["none", "light", "moderate", "high"] as const;
export const PROBLEM_AREAS = ["wrists", "back", "neck", "eyes", "none"] as const;
export const WEAKEST_AREAS = ["mechanics", "game_sense", "consistency", "tilt", "communication"] as const;
export const BREAK_PREFERENCES = ["short_frequent", "long_rare"] as const;

export interface BusyWindow {
  weekday: number; // 1..7, ISO
  start: string; // HH:MM local
  end: string; // HH:MM local, may be 24:00; same day, end > start
}

export interface OnboardingAnswers {
  main_game: string;
  role: string;
  competitive_level: typeof COMPETITIVE_LEVELS[number];
  goal: string;
  upcoming_event_date: string | null;
  available_minutes_per_day: number[]; // 7 entries, Mon..Sun
  busy_windows: BusyWindow[];
  preferred_times: typeof PREFERRED_TIMES[number][];
  sleep: { bed: string; wake: string };
  physical_activity_level: typeof ACTIVITY_LEVELS[number];
  problem_areas: typeof PROBLEM_AREAS[number][];
  weakest_area: typeof WEAKEST_AREAS[number];
  break_preference: typeof BREAK_PREFERENCES[number];
}

export function parseAnswers(raw: unknown): { answers: OnboardingAnswers | null; errors: string[] } {
  const errors: string[] = [];
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) {
    return { answers: null, errors: ["answers must be an object"] };
  }
  const a = raw as Record<string, unknown>;

  const str = (key: string, min: number, max: number): string => {
    const v = a[key];
    if (typeof v !== "string" || v.trim().length < min || v.trim().length > max) {
      errors.push(`${key} must be a string of ${min}-${max} characters`);
      return "";
    }
    return v.trim();
  };
  const oneOf = <T extends string>(key: string, values: readonly T[]): T => {
    const v = a[key];
    if (typeof v !== "string" || !values.includes(v as T)) errors.push(`${key} must be one of ${values.join(", ")}`);
    return v as T;
  };
  const subset = <T extends string>(key: string, values: readonly T[]): T[] => {
    const v = a[key];
    if (!Array.isArray(v) || v.some((x) => typeof x !== "string" || !values.includes(x as T))) {
      errors.push(`${key} must be an array of ${values.join(", ")}`);
      return [];
    }
    return [...new Set(v as T[])];
  };

  const main_game = str("main_game", 1, 60);
  const role = str("role", 1, 40);
  const competitive_level = oneOf("competitive_level", COMPETITIVE_LEVELS);
  const goal = str("goal", 1, 300);

  let upcoming_event_date: string | null = null;
  if (a.upcoming_event_date !== undefined && a.upcoming_event_date !== null) {
    const d = a.upcoming_event_date;
    if (!isIsoDate(d)) {
      errors.push("upcoming_event_date must be YYYY-MM-DD or null");
    } else upcoming_event_date = d;
  }

  const mins = a.available_minutes_per_day;
  if (
    !Array.isArray(mins) || mins.length !== 7 ||
    mins.some((m) => !Number.isInteger(m) || (m as number) < 0 || (m as number) > 1440)
  ) {
    errors.push("available_minutes_per_day must be 7 integers 0..1440 (Mon..Sun)");
  }

  const busy: BusyWindow[] = [];
  if (!Array.isArray(a.busy_windows) || a.busy_windows.length > 70) {
    errors.push("busy_windows must be an array of at most 70 windows");
  } else {
    a.busy_windows.forEach((w, i) => {
      const o = (w ?? {}) as Record<string, unknown>;
      const s = typeof o.start === "string" ? parseHm(o.start) : null;
      const e = typeof o.end === "string" ? parseHm(o.end, true) : null;
      if (
        !Number.isInteger(o.weekday) || (o.weekday as number) < 1 || (o.weekday as number) > 7 || s === null ||
        e === null || e <= s
      ) {
        errors.push(`busy_windows[${i}] must be {weekday 1..7, start HH:MM, end HH:MM} with end after start`);
      } else busy.push({ weekday: o.weekday as number, start: o.start as string, end: o.end as string });
    });
  }

  const preferred_times = subset("preferred_times", PREFERRED_TIMES);

  const sl = (a.sleep ?? {}) as Record<string, unknown>;
  const bed = typeof sl.bed === "string" ? parseHm(sl.bed) : null;
  const wake = typeof sl.wake === "string" ? parseHm(sl.wake) : null;
  if (bed === null || wake === null || bed === wake) {
    errors.push("sleep must be {bed HH:MM, wake HH:MM} with different times");
  }

  const physical_activity_level = oneOf("physical_activity_level", ACTIVITY_LEVELS);
  let problem_areas = subset("problem_areas", PROBLEM_AREAS);
  if (problem_areas.length > 1) problem_areas = problem_areas.filter((p) => p !== "none");
  const weakest_area = oneOf("weakest_area", WEAKEST_AREAS);
  const break_preference = oneOf("break_preference", BREAK_PREFERENCES);

  if (errors.length) return { answers: null, errors };
  return {
    answers: {
      main_game,
      role,
      competitive_level,
      goal,
      upcoming_event_date,
      available_minutes_per_day: mins as number[],
      busy_windows: busy,
      preferred_times,
      sleep: { bed: sl.bed as string, wake: sl.wake as string },
      physical_activity_level,
      problem_areas,
      weakest_area,
      break_preference,
    },
    errors,
  };
}
