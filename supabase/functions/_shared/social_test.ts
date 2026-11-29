import { assert, assertEquals } from "jsr:@std/assert@1";
import {
  autoTeamChallenge,
  boardScore,
  canDeleteAnnouncement,
  goalProgress,
  h2hScore,
  h2hWinner,
  podium,
  rankScores,
  TEAM_CHALLENGE_KINDS,
  teamCan,
  teamChallengeChangeable,
  teamChallengeScore,
  topScorers,
  validAnnouncement,
  validGoal,
  type WeekMetrics,
  weekEndedForAll,
  weekMetrics,
  type WeekQuest,
} from "./social.ts";

const WEEK = "2026-11-16"; // Monday

function quest(date: string, category: WeekQuest["category"], minutes: number, status: WeekQuest["status"]): WeekQuest {
  const start = new Date(`${date}T10:00:00Z`);
  return {
    category,
    status,
    local_date: date,
    starts_at: start.toISOString(),
    ends_at: new Date(start.getTime() + minutes * 60000).toISOString(),
  };
}

function metrics(over: Partial<WeekMetrics>): WeekMetrics {
  return {
    xp: 0,
    completion: null,
    minutes: { Game: 0, Mechanics: 0, Review: 0, Physical: 0, Recovery: 0 },
    break_acks: 0,
    balance_days: 0,
    perfect_days: 0,
    streak: 0,
    ...over,
  };
}

Deno.test("permissions per team role", () => {
  assert(teamCan("owner", "manage_roster"));
  assert(!teamCan("assistant", "manage_roster"));
  assert(teamCan("assistant", "manage_plan"));
  assert(teamCan("assistant", "set_goal"));
  assert(!teamCan("captain", "set_goal"));
  assert(teamCan("captain", "post_announcement"));
  assert(teamCan("captain", "set_team_challenge"));
  assert(!teamCan("captain", "manage_plan"));
  assert(!teamCan("member", "post_announcement"));
  assert(!teamCan("member", "set_team_challenge"));
  assert(!teamCan(null, "post_announcement"));
});

Deno.test("announcements: author or owner/assistant may delete", () => {
  assert(canDeleteAnnouncement("captain", "a", "a"));
  assert(!canDeleteAnnouncement("captain", "a", "b"));
  assert(canDeleteAnnouncement("assistant", "a", "b"));
  assert(canDeleteAnnouncement("owner", "a", "b"));
  assert(!canDeleteAnnouncement("member", "a", "b"));
});

Deno.test("ranking: desc, ties share rank, then name", () => {
  const ranked = rankScores([
    { id: "c", name: "Cara", score: 50 },
    { id: "a", name: "Ann", score: 90 },
    { id: "b", name: "Bob", score: 90 },
    { id: "d", name: "Dan", score: 10 },
  ]);
  assertEquals(ranked.map((r) => [r.id, r.rank]), [["a", 1], ["b", 1], ["c", 3], ["d", 4]]);
});

Deno.test("podium: top 3 ranks with positive score, ties included", () => {
  const rows = [
    { id: "a", name: "A", score: 100 },
    { id: "b", name: "B", score: 80 },
    { id: "c", name: "C", score: 80 },
    { id: "d", name: "D", score: 60 },
    { id: "e", name: "E", score: 0 },
  ];
  assertEquals(podium(rows).map((r) => [r.id, r.rank]), [["a", 1], ["b", 2], ["c", 2]]);
  assertEquals(podium([{ id: "x", name: "X", score: 0 }]), []);
});

Deno.test("team challenge winners: ties share, zero wins nothing", () => {
  assertEquals(topScorers([{ id: "a", name: "A", score: 3 }, { id: "b", name: "B", score: 3 }, { id: "c", name: "C", score: 1 }]), [
    "a",
    "b",
  ]);
  assertEquals(topScorers([{ id: "a", name: "A", score: 0 }]), []);
  assertEquals(topScorers([]), []);
});

Deno.test("h2h winner or tie", () => {
  assertEquals(h2hWinner("c", "o", 120, 95), "c");
  assertEquals(h2hWinner("c", "o", 10, 95), "o");
  assertEquals(h2hWinner("c", "o", 50, 50), null);
});

Deno.test("settlement waits until the week has ended everywhere plus grace", () => {
  assert(!weekEndedForAll(WEEK, new Date("2026-11-22T23:00:00Z")));
  assert(!weekEndedForAll(WEEK, new Date("2026-11-23T17:59:59Z")));
  assert(weekEndedForAll(WEEK, new Date("2026-11-23T18:00:00Z")));
});

Deno.test("team challenge can change only Monday and Tuesday", () => {
  assert(teamChallengeChangeable(WEEK, "2026-11-16"));
  assert(teamChallengeChangeable(WEEK, "2026-11-17"));
  assert(!teamChallengeChangeable(WEEK, "2026-11-18"));
  assert(!teamChallengeChangeable(WEEK, "2026-11-15"));
});

Deno.test("auto-picked team challenge is deterministic and valid", () => {
  const a = autoTeamChallenge("team-1", WEEK);
  assertEquals(autoTeamChallenge("team-1", WEEK), a);
  assert(TEAM_CHALLENGE_KINDS.includes(a));
  const picks = new Set(Array.from({ length: 30 }, (_, i) => autoTeamChallenge(`team-${i}`, WEEK)));
  assert(picks.size > 1);
});

Deno.test("week metrics from quests, xp events and streak days", () => {
  const quests = [
    quest("2026-11-16", "Physical", 45, "completed"),
    quest("2026-11-16", "Game", 90, "completed"),
    quest("2026-11-17", "Mechanics", 30, "skipped"),
    quest("2026-11-17", "Recovery", 15, "completed"),
  ];
  const xp = [
    { kind: "quest" as const, amount: 23 },
    { kind: "quest" as const, amount: 30 },
    { kind: "balance_bonus" as const, amount: 20 },
    { kind: "break" as const, amount: 5 },
    { kind: "break" as const, amount: 0 },
  ];
  const days = [
    { date: "2026-11-15", total: 1, completed: 1 },
    { date: "2026-11-16", total: 2, completed: 2 },
    { date: "2026-11-17", total: 2, completed: 1 },
  ];
  const m = weekMetrics(WEEK, quests, xp, days, "2026-11-18");
  assertEquals(m.xp, 78);
  assertEquals(m.completion, 75);
  assertEquals(m.minutes, { Game: 90, Mechanics: 0, Review: 0, Physical: 45, Recovery: 15 });
  assertEquals(m.break_acks, 2);
  assertEquals(m.balance_days, 1);
  assertEquals(m.perfect_days, 1);
  assertEquals(m.streak, 0); // 11-17 at 50% broke it
  assertEquals(weekMetrics(WEEK, [], [], [], "2026-11-18").completion, null);
});

Deno.test("streak in metrics is taken at week end for past weeks", () => {
  const days = [
    { date: "2026-11-21", total: 1, completed: 1 },
    { date: "2026-11-22", total: 1, completed: 1 },
    { date: "2026-11-23", total: 1, completed: 0 },
    { date: "2026-11-24", total: 1, completed: 0 },
  ];
  assertEquals(weekMetrics(WEEK, [], [], days, "2026-11-25").streak, 2);
});

Deno.test("scores per board, h2h metric and team challenge kind", () => {
  const m = metrics({ xp: 210, completion: 71, minutes: { Game: 120, Mechanics: 60, Review: 30, Physical: 90, Recovery: 15 }, streak: 4 });
  assertEquals(boardScore("xp", m), 210);
  assertEquals(boardScore("completion", m), 71);
  assertEquals(boardScore("physical", m), 90);
  assertEquals(boardScore("recovery", m), 15);
  assertEquals(boardScore("completion", metrics({})), 0);
  assertEquals(h2hScore("physical_minutes", m), 90);
  assertEquals(h2hScore("completion", m), 71);
  assertEquals(teamChallengeScore("streak", m), 4);
  assertEquals(teamChallengeScore("physical_minutes", m), 90);
});

Deno.test("team goal progress and validation", () => {
  const ms = [metrics({ xp: 300, completion: 80 }), metrics({ xp: 200, completion: 61 }), metrics({ xp: 0 })];
  assertEquals(goalProgress("team_xp", ms), 500);
  assertEquals(goalProgress("avg_completion", ms), 71);
  assertEquals(goalProgress("avg_completion", [metrics({})]), 0);
  assert(validGoal("team_xp", 100));
  assert(validGoal("team_xp", 100000));
  assert(!validGoal("team_xp", 99));
  assert(validGoal("avg_completion", 10));
  assert(!validGoal("avg_completion", 101));
  assert(!validGoal("avg_completion", 50.5));
  assert(!validGoal("other", 50));
});

Deno.test("announcement length", () => {
  assert(validAnnouncement("gg"));
  assert(validAnnouncement("x".repeat(280)));
  assert(!validAnnouncement("x".repeat(281)));
  assert(!validAnnouncement("   "));
  assert(!validAnnouncement(42));
});
