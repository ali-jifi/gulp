import { HttpError, must } from "./http.ts";
import { admin } from "./supabase.ts";

export interface Profile {
  id: string;
  display_name: string;
  role: "athlete" | "coach";
  timezone: string;
  avatar_base: number | null;
  break_every_min: number;
  break_len_min: number;
  daily_screen_cap_min: number;
  reminder_lead_min: number;
}

export interface Team {
  id: string;
  name: string;
  coach_id: string;
  invite_code: string;
  created_at: string;
}

// Resolves the caller from the user JWT in the Authorization header.
export async function getCaller(req: Request): Promise<Profile> {
  const token = req.headers.get("Authorization")?.replace(/^Bearer\s+/i, "");
  if (!token) throw new HttpError(401, "unauthorized", "Missing bearer token");

  const { data, error } = await admin.auth.getUser(token);
  if (error || !data.user) throw new HttpError(401, "unauthorized", "Invalid or expired token");

  const profile = must(await admin.from("profiles").select("*").eq("id", data.user.id).maybeSingle());
  if (!profile) throw new HttpError(401, "unauthorized", "No profile for this user");
  return profile as Profile;
}

export async function getCoachedTeam(coachId: string): Promise<Team | null> {
  return must(await admin.from("teams").select("*").eq("coach_id", coachId).maybeSingle()) as Team | null;
}

// The team a user coaches or belongs to.
export async function getTeamFor(userId: string): Promise<Team | null> {
  const coached = await getCoachedTeam(userId);
  if (coached) return coached;
  const m = must(await admin.from("team_members").select("team_id").eq("user_id", userId).maybeSingle());
  if (!m) return null;
  return must(await admin.from("teams").select("*").eq("id", m.team_id).single()) as Team;
}

export async function getTeamMembers(teamId: string): Promise<Profile[]> {
  const rows = must(await admin.from("team_members").select("user_id").eq("team_id", teamId)) ?? [];
  if (rows.length === 0) return [];
  const ids = rows.map((r: { user_id: string }) => r.user_id);
  return must(await admin.from("profiles").select("*").in("id", ids)) as Profile[];
}
