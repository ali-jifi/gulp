import { getCaller, getManagedTeam } from "../_shared/auth.ts";
import { boolField, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const templateId = uuidField(body, "template_id");
  const userId = uuidField(body, "user_id", true);
  const replaceExisting = boolField(body, "replace_existing", true);

  const ctx = await getManagedTeam(caller.id);
  if (!ctx) throw new HttpError(403, "forbidden", "Only a team's coach or assistants can assign templates");
  const team = ctx.team;

  const members = ctx.members.map((m) => m.id);
  const targets = userId ? [userId] : members;
  if (userId && !members.includes(userId)) throw new HttpError(404, "not_found", "User is not on your team");
  if (targets.length === 0) throw new HttpError(409, "conflict", "Your team has no members yet");

  const template = must(
    await admin.from("templates").select("id,is_seed,created_by,template_blocks(*)").eq("id", templateId).maybeSingle(),
  );
  if (!template || !(template.is_seed || template.created_by === caller.id)) {
    throw new HttpError(404, "not_found", "Template not found");
  }

  // Deleting old locked blocks removes their future scheduled quests; completed ones stay (trigger).
  if (replaceExisting) {
    must(await admin.from("schedule_blocks").delete().in("user_id", targets).not("assigned_by", "is", null));
  }

  const rows = targets.flatMap((uid) =>
    template.template_blocks.map((b: Record<string, unknown>) => ({
      user_id: uid,
      title: b.title,
      category: b.category,
      weekday: b.weekday,
      start_time: b.start_time,
      duration_min: b.duration_min,
      assigned_by: caller.id,
      source_template_id: templateId,
      source_template_block_id: b.id,
    }))
  );
  const blocks = must(await admin.from("schedule_blocks").insert(rows).select("id,user_id")) as { user_id: string }[];

  return json({
    template_id: templateId,
    team_id: team.id,
    assigned: targets.map((uid) => ({ user_id: uid, blocks_created: blocks.filter((b) => b.user_id === uid).length })),
    blocks_created: blocks.length,
  });
});
