import { getCaller } from "../_shared/auth.ts";
import { boolField, HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const templateId = uuidField(body, "template_id");
  const replaceExisting = boolField(body, "replace_existing", false);

  const template = must(
    await admin.from("templates").select("id,is_seed,created_by,template_blocks(*)").eq("id", templateId).maybeSingle(),
  );
  if (!template || !(template.is_seed || template.created_by === caller.id)) {
    throw new HttpError(404, "not_found", "Template not found");
  }

  if (replaceExisting) {
    must(await admin.from("schedule_blocks").delete().eq("user_id", caller.id).is("assigned_by", null));
  }

  // Inserting fires the trigger that generates quest instances.
  const rows = template.template_blocks.map((b: Record<string, unknown>) => ({
    user_id: caller.id,
    title: b.title,
    category: b.category,
    weekday: b.weekday,
    start_time: b.start_time,
    duration_min: b.duration_min,
    source_template_id: templateId,
  }));
  const blocks = must(await admin.from("schedule_blocks").insert(rows).select());

  return json({ template_id: templateId, blocks });
});
