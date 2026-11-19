import { getCaller } from "../_shared/auth.ts";
import { addDays, isIsoDate, localDate, weekStart } from "../_shared/dates.ts";
import { HttpError, json, serve } from "../_shared/http.ts";
import { loadWeeklyReview } from "../_shared/proposals.ts";

serve("GET", async (req) => {
  const caller = await getCaller(req);
  const today = localDate(new Date(), caller.timezone);
  const param = new URL(req.url).searchParams.get("week_start");
  if (param !== null && !isIsoDate(param)) throw new HttpError(400, "invalid_request", "week_start must be YYYY-MM-DD");

  // Default: the last completed week. Any date is normalized to its Monday.
  const ws = param ? weekStart(param) : addDays(weekStart(today), -7);
  if (ws > weekStart(today)) throw new HttpError(400, "invalid_request", "week_start is in the future");

  return json({ review: await loadWeeklyReview(caller, ws, today) });
});
