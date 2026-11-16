import { getCaller } from "../_shared/auth.ts";
import { dbError, HttpError, json, must, readBody, serve, stringField } from "../_shared/http.ts";
import { admin } from "../_shared/supabase.ts";

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const name = stringField(await readBody(req), "name", 1, 60);

  if (caller.role !== "coach") throw new HttpError(403, "forbidden", "Only coaches can create teams");
  if (must(await admin.from("teams").select("id").eq("coach_id", caller.id).maybeSingle())) {
    throw new HttpError(409, "conflict", "You already coach a team");
  }
  if (must(await admin.from("team_members").select("team_id").eq("user_id", caller.id).maybeSingle())) {
    throw new HttpError(409, "conflict", "Leave your current team before creating one");
  }

  // invite_code defaults to a random code; retry on the rare collision.
  for (let attempt = 0; attempt < 5; attempt++) {
    const { data, error } = await admin.from("teams").insert({ name, coach_id: caller.id }).select().single();
    if (!error) return json({ team: data }, 201);
    if (!(error.code === "23505" && error.message.includes("invite_code"))) throw dbError(error);
  }
  throw new HttpError(500, "internal", "Could not allocate an invite code");
});
