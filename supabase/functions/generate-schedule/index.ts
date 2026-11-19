import { getCaller } from "../_shared/auth.ts";
import { localDate } from "../_shared/dates.ts";
import { HttpError, json, must, readBody, serve } from "../_shared/http.ts";
import { createCerebrasChat, LlmError } from "../_shared/llm.ts";
import { ANSWERS_VERSION, parseAnswers } from "../_shared/onboarding.ts";
import { generateInitial } from "../_shared/planner.ts";
import {
  citedGuidelines,
  enforceRateLimit,
  failGeneration,
  loadCurrentBlocks,
  plannerProfile,
  storePending,
} from "../_shared/proposals.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const { answers, errors } = parseAnswers((await readBody(req)).answers);
  if (!answers) throw new HttpError(400, "invalid_request", "Invalid questionnaire answers", { errors });

  // Saved even if generation fails, so the client can fall back to templates without losing them.
  must(
    await admin.from("onboarding_answers").upsert({
      user_id: caller.id,
      answers,
      version: ANSWERS_VERSION,
      updated_at: new Date().toISOString(),
    }),
  );
  await enforceRateLimit(caller.id);

  const locked = (await loadCurrentBlocks(caller.id)).filter((b) => b.locked);
  const profile = plannerProfile(caller);
  const today = localDate(new Date(), caller.timezone);
  const input_snapshot = { answers, settings: profile, locked_blocks: locked, today };

  let result;
  try {
    result = await generateInitial({ answers, profile, today, locked }, createCerebrasChat());
  } catch (e) {
    if (e instanceof LlmError) await failGeneration(e, { user_id: caller.id, kind: "initial", input_snapshot });
    throw e;
  }

  const proposal = await storePending({
    user_id: caller.id,
    kind: "initial",
    input_snapshot,
    proposed_blocks: result.blocks,
    summary: result.summary,
    model: result.model,
  });

  return json({
    proposal_id: proposal.id,
    kind: "initial",
    summary: result.summary,
    blocks: result.blocks,
    guidelines: citedGuidelines(result.blocks.flatMap((b) => b.guideline_ids)),
    model: result.model,
    created_at: proposal.created_at,
  });
});
