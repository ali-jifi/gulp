import { getCaller, getCoachedTeam, getTeamMembers } from "../_shared/auth.ts";
import { boolField, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";

const CATEGORIES = ["Game", "Mechanics", "Review", "Physical", "Recovery"];

function bad(msg: string): never {
  throw new HttpError(400, "invalid_request", msg);
}

function parseChanges(raw: unknown): Record<string, unknown> {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) bad("changes must be an object");
  const c = raw as Record<string, unknown>;
  const out: Record<string, unknown> = {};
  if ("title" in c) {
    if (typeof c.title !== "string" || c.title.trim().length < 1 || c.title.trim().length > 80) {
      bad("title must be 1-80 chars");
    }
    out.title = c.title.trim();
  }
  if ("category" in c) {
    if (!CATEGORIES.includes(c.category as string)) bad(`category must be one of ${CATEGORIES.join(", ")}`);
    out.category = c.category;
  }
  if ("weekday" in c) {
    if (!Number.isInteger(c.weekday) || (c.weekday as number) < 1 || (c.weekday as number) > 7) {
      bad("weekday must be 1-7");
    }
    out.weekday = c.weekday;
  }
  if ("start_time" in c) {
    if (typeof c.start_time !== "string" || !/^([01]\d|2[0-3]):[0-5]\d(:00)?$/.test(c.start_time)) {
      bad("start_time must be HH:MM");
    }
    out.start_time = c.start_time;
  }
  if ("duration_min" in c) {
    const d = c.duration_min as number;
    if (!Number.isInteger(d) || d < 15 || d > 240) bad("duration_min must be 15-240");
    out.duration_min = d;
  }
  if ("notes" in c) {
    if (c.notes !== null && (typeof c.notes !== "string" || c.notes.length > 2000)) {
      bad("notes must be a string or null");
    }
    out.notes = c.notes;
  }
  if ("active" in c) {
    if (typeof c.active !== "boolean") bad("active must be a boolean");
    out.active = c.active;
  }
  if (Object.keys(out).length === 0) bad("changes is empty");
  return out;
}

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const blockId = uuidField(body, "block_id");
  const applyToTeam = boolField(body, "apply_to_team", false);
  const changes = parseChanges(body.changes);

  const team = await getCoachedTeam(caller.id);
  if (!team) throw new HttpError(403, "forbidden", "Only a team's coach can edit assigned blocks");
  const members = (await getTeamMembers(team.id)).map((m) => m.id);

  const block = must(await admin.from("schedule_blocks").select("*").eq("id", blockId).maybeSingle());
  if (!block || !members.includes(block.user_id)) throw new HttpError(404, "not_found", "Block not found on your team");
  if (block.assigned_by === null) {
    throw new HttpError(403, "forbidden", "Athletes' own blocks can't be edited by the coach");
  }

  let query = admin.from("schedule_blocks").update(changes).not("assigned_by", "is", null).in("user_id", members);
  query = applyToTeam && block.source_template_block_id
    ? query.eq("source_template_block_id", block.source_template_block_id)
    : query.eq("id", blockId);

  // The update trigger replaces future scheduled quests; completed/skipped/missed quests are untouched (C4).
  const blocks = must(await query.select());
  return json({ blocks });
});
