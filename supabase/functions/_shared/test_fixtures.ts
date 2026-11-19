import type { OnboardingAnswers } from "./onboarding.ts";

export const answers: OnboardingAnswers = {
  main_game: "Valorant",
  role: "Duelist",
  competitive_level: "collegiate",
  goal: "Reach Immortal",
  upcoming_event_date: null,
  available_minutes_per_day: [180, 180, 180, 180, 180, 240, 120],
  busy_windows: [{ weekday: 1, start: "09:00", end: "15:00" }],
  preferred_times: ["evening"],
  sleep: { bed: "23:30", wake: "07:30" },
  physical_activity_level: "light",
  problem_areas: ["wrists"],
  weakest_area: "mechanics",
  break_preference: "short_frequent",
};
