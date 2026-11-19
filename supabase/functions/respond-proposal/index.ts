import { getCaller } from "../_shared/auth.ts";
import { dbError, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { parseAnswers } from "../_shared/onboarding.ts";
import { checkChanges } from "../_shared/planner.ts";
import { loadCurrentBlocks } from "../_shared/proposals.ts";
import { type Change, type PlanBlock, validateSchedule } from "../_shared/schedule.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const proposalId = uuidField(body, "proposal_id");
  const decision = body.decision;
  if (decision !== "accept" && decision !== "reject") {
    throw new HttpError(400, "invalid_request", "decision must be accept or reject");
  }
  const rawIdx = body.accepted_change_indexes;
  if (
    rawIdx !== undefined && rawIdx !== null &&
    (!Array.isArray(rawIdx) || rawIdx.some((i) => !Number.isInteger(i) || i < 0))
  ) {
    throw new HttpError(400, "invalid_request", "accepted_change_indexes must be an array of non-negative integers");
  }

  const p = must(
    await admin.from("schedule_proposals").select("*").eq("id", proposalId).eq("user_id", caller.id).maybeSingle(),
  );
  if (!p) throw new HttpError(404, "not_found", "Proposal not found");
  if (p.status !== "pending") throw new HttpError(409, "conflict", `Proposal is already ${p.status}`);

  let indexes: number[] | null = null;
  if (decision === "accept") {
    // Re-validate against the schedule as it is now (coach blocks may have changed since the proposal).
    const answers = parseAnswers(p.input_snapshot?.answers).answers;
    if (!answers) throw new HttpError(409, "conflict", "Proposal input is no longer valid; generate a new one");
    const ctx = { answers, daily_screen_cap_min: caller.daily_screen_cap_min };
    const current = await loadCurrentBlocks(caller.id);
    let errors: string[];

    if (p.kind === "initial") {
      if (Array.isArray(rawIdx) && rawIdx.length > 0) {
        throw new HttpError(400, "invalid_request", "accepted_change_indexes only applies to adaptive proposals");
      }
      const locked = current.filter((b) => b.locked);
      errors = validateSchedule([...(p.proposed_blocks as PlanBlock[]), ...locked], ctx).map((i) => i.message);
    } else {
      const changes = (p.changes ?? []) as Change[];
      indexes = rawIdx ? [...new Set(rawIdx as number[])].sort((a, b) => a - b) : changes.map((_, i) => i);
      if (indexes.some((i) => i >= changes.length)) {
        throw new HttpError(400, "invalid_request", `Change indexes must be below ${changes.length}`);
      }
      errors = checkChanges(indexes.map((i) => changes[i]), current, ctx);
    }
    if (errors.length) {
      throw new HttpError(409, "conflict", "The proposal no longer fits your schedule", { errors });
    }
  }

  const { data, error } = await admin.rpc("apply_schedule_proposal", {
    p_user: caller.id,
    p_proposal: proposalId,
    p_accept: decision === "accept",
    p_change_indexes: indexes,
  });
  if (error) throw dbError(error);

  const blocks = must(
    await admin.from("schedule_blocks").select("*").eq("user_id", caller.id).eq("active", true)
      .order("weekday").order("start_time"),
  );
  return json({ proposal: data, blocks });
});
