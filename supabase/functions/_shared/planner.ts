// LLM orchestration: prompt -> parse -> validate -> one re-prompt with the errors -> llm_invalid_output.

import { knownGuidelineIds } from "./guidelines.ts";
import { type ChatFn, type ChatMessage, type JsonSchemaFormat, LlmError } from "./llm.ts";
import type { OnboardingAnswers } from "./onboarding.ts";
import {
  ADAPTIVE_FORMAT,
  adaptiveSystemPrompt,
  adaptiveUserPrompt,
  fixPrompt,
  INITIAL_FORMAT,
  initialSystemPrompt,
  initialUserPrompt,
  type PlannerProfile,
} from "./prompts.ts";
import type { WeeklyReview } from "./review.ts";
import {
  applyChanges,
  type Change,
  type CurrentBlock,
  newIssues,
  type PlanBlock,
  type ScheduleContext,
  validateSchedule,
} from "./schedule.ts";
import type { Category } from "./xp.ts";

export interface GeneratedBlock extends PlanBlock {
  rationale: string;
  guideline_ids: string[];
}

export interface ProposedChange extends Change {
  before: (PlanBlock & { id: string }) | null;
}

const MAX_TEXT = 300;
/** The UI uses no em or en dashes: ", " in prose, ": " in titles ("Physical - Run" style titles become "Physical: Run"). */
export const noDashes = (s: string, sep = ", ") => s.replace(/\s*[–—]\s*/g, sep);
const clip = (s: unknown, max = MAX_TEXT, sep = ", ") =>
  typeof s === "string" ? noDashes(s.trim().replace(/\s+/g, " "), sep).slice(0, max) : "";

export function parseJsonContent(content: string): unknown {
  const text = content.trim().replace(/^```(?:json)?\s*/i, "").replace(/\s*```$/, "");
  try {
    return JSON.parse(text);
  } catch {
    return undefined;
  }
}

function parsePlanBlock(raw: unknown, where: string, errors: string[]): PlanBlock | null {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) {
    errors.push(`${where} must be an object`);
    return null;
  }
  const o = raw as Record<string, unknown>;
  if (
    typeof o.title !== "string" || typeof o.category !== "string" || typeof o.weekday !== "number" ||
    typeof o.start_time !== "string" || typeof o.duration_min !== "number"
  ) {
    errors.push(`${where} needs title, category, weekday, start_time and duration_min`);
    return null;
  }
  return {
    title: clip(o.title, 80, ": "),
    category: o.category as Category,
    weekday: o.weekday,
    start_time: o.start_time.trim(),
    duration_min: o.duration_min,
  };
}

export function parseInitialOutput(content: string): { summary: string; blocks: GeneratedBlock[]; errors: string[] } {
  const errors: string[] = [];
  const data = parseJsonContent(content) as Record<string, unknown> | undefined;
  if (!data || typeof data !== "object" || !Array.isArray(data.blocks)) {
    return { summary: "", blocks: [], errors: ["Reply must be a JSON object with summary and blocks"] };
  }
  const blocks: GeneratedBlock[] = [];
  data.blocks.forEach((raw, i) => {
    const b = parsePlanBlock(raw, `blocks[${i}]`, errors);
    if (b) {
      const o = raw as Record<string, unknown>;
      blocks.push({ ...b, rationale: clip(o.rationale), guideline_ids: knownGuidelineIds(o.guideline_ids) });
    }
  });
  return { summary: clip(data.summary, 1000), blocks, errors };
}

export function parseAdaptiveOutput(content: string): { summary: string; changes: Change[]; errors: string[] } {
  const errors: string[] = [];
  const data = parseJsonContent(content) as Record<string, unknown> | undefined;
  if (!data || typeof data !== "object" || !Array.isArray(data.changes)) {
    return { summary: "", changes: [], errors: ["Reply must be a JSON object with summary and changes"] };
  }
  if (data.changes.length > 20) errors.push("At most 20 changes");
  const changes: Change[] = [];
  data.changes.slice(0, 20).forEach((raw, i) => {
    const o = (raw ?? {}) as Record<string, unknown>;
    const action = o.action as Change["action"];
    if (!["add", "remove", "modify"].includes(action)) {
      errors.push(`changes[${i}].action must be add, remove or modify`);
      return;
    }
    const after = action === "remove" || o.after === null || o.after === undefined
      ? null
      : parsePlanBlock(o.after, `changes[${i}].after`, errors);
    changes.push({
      action,
      block_id: action === "add" ? null : typeof o.block_id === "string" ? o.block_id : null,
      after,
      reason: clip(o.reason),
      guideline_ids: knownGuidelineIds(o.guideline_ids),
    });
  });
  return { summary: clip(data.summary, 1000), changes, errors };
}

async function withRetry<T>(
  chat: ChatFn,
  system: string,
  user: string,
  format: JsonSchemaFormat,
  check: (content: string) => { value: T; errors: string[] },
): Promise<T & { model: string }> {
  const messages: ChatMessage[] = [{ role: "system", content: system }, { role: "user", content: user }];
  let errors: string[] = [];
  for (let attempt = 0; attempt < 2; attempt++) {
    const { content, model } = await chat(messages, format);
    const result = check(content);
    if (result.errors.length === 0) return { ...result.value, model };
    errors = result.errors;
    messages.push({ role: "assistant", content }, { role: "user", content: fixPrompt(errors.slice(0, 30)) });
  }
  throw new LlmError("llm_invalid_output", "The generated schedule did not pass validation", {
    errors: errors.slice(0, 30),
  });
}

export interface PlannerInput {
  answers: OnboardingAnswers;
  profile: PlannerProfile;
  today: string;
}

export function generateInitial(input: PlannerInput & { locked: CurrentBlock[] }, chat: ChatFn) {
  const ctx: ScheduleContext = { answers: input.answers, daily_screen_cap_min: input.profile.daily_screen_cap_min };
  return withRetry(
    chat,
    initialSystemPrompt(input.profile),
    initialUserPrompt(input.answers, input.profile, input.locked, input.today),
    INITIAL_FORMAT,
    (content) => {
      const parsed = parseInitialOutput(content);
      const errors = [...parsed.errors];
      if (!errors.length) {
        if (!parsed.blocks.length) errors.push("blocks must not be empty");
        errors.push(...validateSchedule([...parsed.blocks, ...input.locked], ctx).map((i) => i.message));
      }
      return { value: { summary: parsed.summary, blocks: parsed.blocks }, errors };
    },
  );
}

// Validates adaptive changes against the current week: no locked-block edits and no new rule violations.
export function checkChanges(changes: Change[], current: CurrentBlock[], ctx: ScheduleContext): string[] {
  const applied = applyChanges(current, changes);
  if (applied.errors.length) return applied.errors;
  return newIssues(validateSchedule(applied.blocks, ctx), validateSchedule(current, ctx)).map((i) => i.message);
}

export function withBefore(changes: Change[], current: CurrentBlock[]): ProposedChange[] {
  const byId = new Map(current.map((b) => [b.id, b]));
  return changes.map((c) => {
    const b = c.block_id ? byId.get(c.block_id) : undefined;
    const before = b
      ? {
        id: b.id,
        title: b.title,
        category: b.category,
        weekday: b.weekday,
        start_time: b.start_time,
        duration_min: b.duration_min,
      }
      : null;
    return { ...c, before };
  });
}

export function generateAdaptation(
  input: PlannerInput & { current: CurrentBlock[]; review: WeeklyReview },
  chat: ChatFn,
) {
  const ctx: ScheduleContext = { answers: input.answers, daily_screen_cap_min: input.profile.daily_screen_cap_min };
  return withRetry(
    chat,
    adaptiveSystemPrompt(input.profile),
    adaptiveUserPrompt(input.answers, input.profile, input.current, input.review, input.today),
    ADAPTIVE_FORMAT,
    (content) => {
      const parsed = parseAdaptiveOutput(content);
      const errors = parsed.errors.length ? parsed.errors : checkChanges(parsed.changes, input.current, ctx);
      return { value: { summary: parsed.summary, changes: withBefore(parsed.changes, input.current) }, errors };
    },
  );
}
