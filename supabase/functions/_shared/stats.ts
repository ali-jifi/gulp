import type { Profile } from "./auth.ts";
import { addDays, localDate, weekStart } from "./dates.ts";
import { must } from "./http.ts";
import { admin } from "./supabase.ts";
import { computeStreak, type DayStat, levelForXp, streakBonusPct, unlockedCosmetics, xpForLevel } from "./xp.ts";

// Streaks are computed from at most this many days of history.
export const STREAK_LOOKBACK_DAYS = 90;

export interface QuestDay {
  local_date: string;
  total: number;
  completed: number;
  skipped: number;
  missed: number;
  scheduled: number;
}

export interface PlayerStats {
  total_xp: number;
  level: number;
  level_xp_start: number;
  next_level_xp: number;
  weekly_xp: number;
  day_xp: number;
  streak_days: number;
  streak_bonus_pct: number;
  cosmetics: string[];
}

export function toDayStats(days: QuestDay[]): DayStat[] {
  return days.map((d) => ({ date: d.local_date, total: d.total, completed: d.completed }));
}

export async function loadQuestDays(userId: string, from: string, to: string): Promise<QuestDay[]> {
  return must(
    await admin.from("quest_days").select("local_date,total,completed,skipped,missed,scheduled")
      .eq("user_id", userId).gte("local_date", from).lte("local_date", to).order("local_date"),
  ) as QuestDay[];
}

// Stats as of "now" in the player's own timezone (weekly XP resets Monday 00:00 local).
export async function loadPlayerStats(player: Profile, now = new Date()): Promise<PlayerStats & { days: QuestDay[] }> {
  const today = localDate(now, player.timezone);
  const [days, totals, weekly, todayXp] = await Promise.all([
    loadQuestDays(player.id, addDays(today, -STREAK_LOOKBACK_DAYS), addDays(today, 14)),
    admin.from("user_xp_totals").select("total_xp").eq("user_id", player.id).maybeSingle().then(must),
    admin.from("weekly_xp").select("xp").eq("user_id", player.id).eq("week_start", weekStart(today)).maybeSingle().then(
      must,
    ),
    admin.from("xp_events").select("amount").eq("user_id", player.id).eq("local_date", today).then(must),
  ]);

  const total = (totals as { total_xp: number } | null)?.total_xp ?? 0;
  const level = levelForXp(total);
  const streak = computeStreak(toDayStats(days), today);
  return {
    total_xp: total,
    level,
    level_xp_start: xpForLevel(level),
    next_level_xp: xpForLevel(level + 1),
    weekly_xp: (weekly as { xp: number } | null)?.xp ?? 0,
    day_xp: (todayXp as { amount: number }[]).reduce((s, r) => s + r.amount, 0),
    streak_days: streak,
    streak_bonus_pct: streakBonusPct(streak),
    cosmetics: unlockedCosmetics(level),
    days,
  };
}

export interface LeaderboardEntry {
  rank: number;
  user_id: string;
  display_name: string;
  avatar_base: number | null;
  level: number;
  weekly_xp: number;
  streak_days: number;
}

// Ties share a rank (1, 2, 2, 4).
export function rankLeaderboard(players: Profile[], stats: Map<string, PlayerStats>): LeaderboardEntry[] {
  const rows = players
    .map((p) => {
      const s = stats.get(p.id)!;
      return {
        user_id: p.id,
        display_name: p.display_name,
        avatar_base: p.avatar_base,
        level: s.level,
        weekly_xp: s.weekly_xp,
        streak_days: s.streak_days,
      };
    })
    .sort((a, b) => b.weekly_xp - a.weekly_xp || a.display_name.localeCompare(b.display_name));
  let rank = 0;
  return rows.map((r, i) => {
    if (i === 0 || rows[i - 1].weekly_xp !== r.weekly_xp) rank = i + 1;
    return { rank, ...r };
  });
}
