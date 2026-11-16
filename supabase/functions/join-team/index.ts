import { getCaller } from "../_shared/auth.ts";
import { dbError, HttpError, json, must, readBody, serve } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const raw = (await readBody(req)).invite_code;
  const code = typeof raw === "string" ? raw.trim().toUpperCase() : "";
  if (!/^[A-Z0-9]{6}$/.test(code)) {
    throw new HttpError(400, "invalid_request", "invite_code must be 6 letters or digits");
  }

  const team = must(await admin.from("teams").select("id,name,coach_id").eq("invite_code", code).maybeSingle());
  if (!team) throw new HttpError(404, "not_found", "No team with that invite code");
  if (must(await admin.from("teams").select("id").eq("coach_id", caller.id).maybeSingle())) {
    throw new HttpError(409, "conflict", "Coaches can't join a team as a member");
  }

  const { data, error } = await admin.from("team_members").insert({ team_id: team.id, user_id: caller.id }).select()
    .single();
  if (error?.code === "23505") throw new HttpError(409, "conflict", "You are already in a team");
  if (error) throw dbError(error);

  return json({ team, joined_at: data.joined_at }, 201);
});
