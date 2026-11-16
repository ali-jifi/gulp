import { getCaller } from "../_shared/auth.ts";
import { HttpError, json, must, readBody, serve, uuidField } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";
import { canSkip } from "../_shared/xp.ts";

const REASONS = ["sick", "school", "rest", "other"];

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);
  const questId = uuidField(body, "quest_id");
  const reason = body.reason;
  if (typeof reason !== "string" || !REASONS.includes(reason)) {
    throw new HttpError(400, "invalid_request", `reason must be one of ${REASONS.join(", ")}`);
  }

  const quest = must(
    await admin.from("quest_instances").select("status,ends_at").eq("id", questId).eq("user_id", caller.id)
      .maybeSingle(),
  );
  if (!quest) throw new HttpError(404, "not_found", "Quest not found");
  if (quest.status !== "scheduled") throw new HttpError(409, "conflict", `Quest is already ${quest.status}`);
  if (!canSkip(new Date(quest.ends_at), new Date())) {
    throw new HttpError(422, "outside_window", "Quest can no longer be skipped");
  }

  const updated = must(
    await admin.from("quest_instances").update({ status: "skipped", skip_reason: reason })
      .eq("id", questId).eq("status", "scheduled").select().maybeSingle(),
  );
  if (!updated) throw new HttpError(409, "conflict", "Quest was updated concurrently");
  return json({ quest: updated });
});
