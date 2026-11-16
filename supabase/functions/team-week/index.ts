import { getCaller, getCoachedTeam, getTeamMembers } from "../_shared/auth.ts";
import { localDate, weekDates, weekStart } from "../_shared/dates.ts";
import { HttpError, json, serve } from "../_shared/http.ts";
import { loadPlayerStats, type PlayerStats, rankLeaderboard } from "../_shared/stats.ts";

function pct(completed: number, total: number): number | null {
  return total === 0 ? null : Math.round((completed / total) * 100);
}

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const team = await getCoachedTeam(caller.id);
  if (!team) throw new HttpError(403, "forbidden", "Only a team's coach can view the team week");

  // Grid columns are the coach's local Mon..Sun; each athlete's quests are bucketed by their own local date.
  const dates = weekDates(weekStart(localDate(new Date(), caller.timezone)));
  const members = await getTeamMembers(team.id);
  const loaded = await Promise.all(members.map((m) => loadPlayerStats(m)));
  const stats = new Map<string, PlayerStats>(members.map((m, i) => [m.id, loaded[i]]));

  const athletes = members.map((m, i) => {
    const byDate = new Map(loaded[i].days.map((d) => [d.local_date, d]));
    const days = dates.map((date, idx) => {
      const d = byDate.get(date);
      const counts = {
        total: d?.total ?? 0,
        completed: d?.completed ?? 0,
        skipped: d?.skipped ?? 0,
        missed: d?.missed ?? 0,
        scheduled: d?.scheduled ?? 0,
      };
      return { date, weekday: idx + 1, ...counts, completion_pct: pct(counts.completed, counts.total) };
    });
    const total = days.reduce((s, d) => s + d.total, 0);
    const completed = days.reduce((s, d) => s + d.completed, 0);
    return {
      user_id: m.id,
      display_name: m.display_name,
      avatar_base: m.avatar_base,
      level: loaded[i].level,
      weekly_xp: loaded[i].weekly_xp,
      streak_days: loaded[i].streak_days,
      week_total: total,
      week_completed: completed,
      week_completion_pct: pct(completed, total),
      days,
    };
  }).sort((a, b) => a.display_name.localeCompare(b.display_name));

  return json({
    team: { id: team.id, name: team.name, invite_code: team.invite_code },
    week_start: dates[0],
    dates,
    athletes,
    leaderboard: rankLeaderboard(members, stats),
  });
});
