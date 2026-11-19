import { getCaller } from "../_shared/auth.ts";
import { addDays, isIsoDate, localDate, weekStart } from "../_shared/dates.ts";
import { HttpError, json, must, serve } from "../_shared/http.ts";
import { createCerebrasChat, LlmError } from "../_shared/llm.ts";
import { generateAdaptation, type ProposedChange } from "../_shared/planner.ts";
import {
  citedGuidelines,
  enforceRateLimit,
  failGeneration,
  loadAnswers,
  loadCurrentBlocks,
  loadWeeklyReview,
  plannerProfile,
  storePending,
} from "../_shared/proposals.ts";
import { applyChanges } from "../_shared/schedule.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await req.json().catch(() => ({})) ?? {};
  const today = localDate(new Date(), caller.timezone);
  if (body.week_start !== undefined && body.week_start !== null && !isIsoDate(body.week_start)) {
    throw new HttpError(400, "invalid_request", "week_start must be YYYY-MM-DD");
  }
  // The reviewed week; default: the last completed week.
  const ws = body.week_start ? weekStart(body.week_start) : addDays(weekStart(today), -7);
  if (ws >= weekStart(today)) throw new HttpError(400, "invalid_request", "week_start must be a past week");

  const existing = must(
    await admin.from("schedule_proposals").select("*").eq("user_id", caller.id).eq("kind", "adaptive")
      .eq("status", "pending").eq("week_start", ws).maybeSingle(),
  );
  if (existing) {
    return json(view(existing, existing.input_snapshot?.review ?? null, true));
  }

  const answers = await loadAnswers(caller.id);
  if (!answers) throw new HttpError(409, "onboarding_required", "Complete the onboarding questionnaire first");
  await enforceRateLimit(caller.id);

  const current = await loadCurrentBlocks(caller.id);
  const review = await loadWeeklyReview(caller, ws, today);
  const profile = plannerProfile(caller);
  const input_snapshot = { answers, settings: profile, current_blocks: current, review, today };

  let result;
  try {
    result = await generateAdaptation({ answers, profile, today, current, review }, createCerebrasChat());
  } catch (e) {
    if (e instanceof LlmError) {
      await failGeneration(e, { user_id: caller.id, kind: "adaptive", input_snapshot, week_start: ws });
    }
    throw e;
  }

  const proposed_blocks = applyChanges(current, result.changes).blocks.filter((b) => !b.locked)
    .map(({ locked: _locked, ...b }) => ({ id: null, ...b }));
  const row = {
    user_id: caller.id,
    kind: "adaptive",
    week_start: ws,
    input_snapshot,
    proposed_blocks,
    changes: result.changes,
    summary: result.summary,
    model: result.model,
  };
  const stored = await storePending(row);
  return json(view({ ...row, ...stored }, review, false));
});

// deno-lint-ignore no-explicit-any
function view(p: any, review: unknown, existing: boolean) {
  const changes = (p.changes ?? []) as ProposedChange[];
  return {
    proposal_id: p.id,
    kind: "adaptive",
    week_start: p.week_start,
    summary: p.summary,
    changes,
    blocks: p.proposed_blocks,
    review,
    guidelines: citedGuidelines(changes.flatMap((c) => c.guideline_ids)),
    model: p.model,
    created_at: p.created_at,
    existing,
  };
}
