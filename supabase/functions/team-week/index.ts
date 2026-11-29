import { getCaller, getManagedTeam } from "../_shared/auth.ts";
import { Players } from "../_shared/cosmetics.ts";
import { localDate, weekDates, weekStart } from "../_shared/dates.ts";
import { HttpError, json, serve } from "../_shared/http.ts";
import { type PlayerStats, rankLeaderboard } from "../_shared/stats.ts";

function pct(completed: number, total: number): number | null {
  return total === 0 ? null : Math.round((completed / total) * 100);
}

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const ctx = await getManagedTeam(caller.id);
  if (!ctx) throw new HttpError(403, "forbidden", "Only a team's coach or assistants can view the team week");
  const { team, members } = ctx;

  // Grid columns are the coach's local Mon..Sun; each athlete's quests are bucketed by their own local date.
  const players = new Players();
  players.addTeam(ctx);
  const dates = weekDates(weekStart(localDate(players.now, ctx.owner.timezone)));
  const ids = members.map((m) => m.id);
  await players.syncItems(ids);
  const loaded = await Promise.all(ids.map((id) => players.statsOf(id)));
  const stats = new Map<string, PlayerStats>(members.map((m, i) => [m.id, loaded[i]]));
  const cards = await players.cards(ids);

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
      card: cards.get(m.id)!,
    };
  }).sort((a, b) => a.display_name.localeCompare(b.display_name));

  return json({
    team: { id: team.id, name: team.name, invite_code: ctx.role === "owner" ? team.invite_code : null },
    week_start: dates[0],
    dates,
    athletes,
    leaderboard: rankLeaderboard(members, stats).map((e) => ({ ...e, card: cards.get(e.user_id)! })),
  });
});
