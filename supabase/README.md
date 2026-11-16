# TimeQuest Supabase backend

This file is the contract between the backend and the WinUI client. All JSON field names are **snake_case**.
All timestamps are ISO 8601 UTC (`timestamptz`). Dates (`local_date`, `week_start`) are `YYYY-MM-DD` in the
**owner's** local time zone (`profiles.timezone`, an IANA id).

```
supabase/
  config.toml                 local stack config (Discord OAuth, loopback redirects)
  migrations/                 schema, RLS, quest generation + pg_cron, XP functions, seed templates
  functions/_shared/          cors, http helpers, service-role client, auth, xp.ts rules (+ xp_test.ts)
  functions/<name>/index.ts   one Edge Function per folder
```

## Enum values

| Enum | Values (exact strings) |
| --- | --- |
| `block_category` | `Game`, `Mechanics`, `Review`, `Physical`, `Recovery` (**capitalized**) |
| `quest_status` | `scheduled`, `completed`, `skipped`, `missed` |
| `skip_reason` | `sick`, `school`, `rest`, `other` |
| `xp_kind` | `quest`, `balance_bonus`, `streak_bonus`, `break` |
| `user_role` | `athlete`, `coach` |

## Auth

- Email/password: `signUp` with `options.data = { role, display_name, timezone, avatar_base }`. A trigger creates the
  `profiles` row from that metadata (defaults: `athlete`, email local part, `UTC`, `1`; invalid time zones fall back to `UTC`).
- Discord: OAuth with PKCE through the system browser, redirect to `http://127.0.0.1:<port>/...` (allowed by
  `additional_redirect_urls`). Discord sign-ups get role `athlete` and the Discord global name; the client then updates
  `profiles.role` / `timezone` / `avatar_base` during onboarding (the user may update their own profile row).

## Direct table access (PostgREST, under RLS)

The client uses the user's JWT. Everything not listed here is read-only or not visible.

| Relation | Read | Write | Columns |
| --- | --- | --- | --- |
| `profiles` | own row | update own row | `id, display_name, role, timezone, avatar_base (int 1..6), break_every_min (30..120, default 60), break_len_min (1..30, default 10), daily_screen_cap_min (30..1440, default 480), reminder_lead_min (0..60, default 10), created_at` |
| `schedule_blocks` | own rows | insert/update/delete own rows **with `assigned_by` null** | `id, user_id, title (1..80), category, weekday (1..7, 1=Mon, ISO), start_time ("HH:MM:SS", local), duration_min (15..240), notes (<=2000, nullable), assigned_by (null = own block, not null = coach-locked), source_template_id, source_template_block_id, active, created_at, updated_at`. A block may not run past local midnight (`start + duration <= 24:00`). On insert, set `user_id` to the caller and leave `assigned_by` null. |
| `quest_instances` | own rows (coach: also team members') | none (use Edge Functions) | `id, block_id (nullable: block deleted), user_id, title, category, local_date, starts_at, ends_at, status, completed_at, skip_reason, created_at` |
| `xp_events` | own rows | none | `id, user_id, quest_id, amount (>= 0), kind, local_date, created_at` |
| `templates` | seed templates | none | `id, name, description, target_hours_week, created_by, is_seed, created_at` |
| `template_blocks` | blocks of visible templates | none | `id, template_id, title, category, weekday, start_time, duration_min` |
| `teams` | own team (as coach or member) | coach may update `name` | `id, name, coach_id, invite_code, created_at` |
| `team_members` | rows of own team | delete own row (leave team); coach may delete members | `team_id, user_id, joined_at` |

Views (read-only):

| View | Rows | Columns |
| --- | --- | --- |
| `user_xp_totals` | caller only (no row = 0 XP, level 1) | `user_id, total_xp, level, level_xp_start, next_level_xp` |
| `weekly_xp` | caller only | `user_id, week_start (local Monday), xp` |
| `quest_days` | caller (coach: team members too) | `user_id, local_date, total, completed, skipped, missed, scheduled` |
| `team_directory` | everyone on the caller's team incl. the coach | `team_id, user_id, display_name, avatar_base, role, is_coach` |
| `coach_team_blocks` | coach only: team members' blocks | same columns as `schedule_blocks`; `notes` is null on athletes' own (unassigned) blocks |

Quest instances are created by the server, never by the client: inserting/updating/deleting a `schedule_block` (or
changing `profiles.timezone`) regenerates that user's future `scheduled` instances immediately (trigger), and a pg_cron
job (`generate-quest-instances`, daily 03:00 UTC) keeps them 14 days ahead and marks `scheduled` quests `missed`
6 hours after `ends_at`. Edits only affect future `scheduled` instances; completed/skipped/missed ones are never changed.
A block yields at most one instance per local day.

## Realtime

`schedule_blocks` and `quest_instances` are in the `supabase_realtime` publication (RLS applied, replica identity full).
Subscribe with `postgres_changes`:

| Channel | Table | Events | Filter |
| --- | --- | --- | --- |
| `schedule:<uid>` | `public.schedule_blocks` | `*` | `user_id=eq.<uid>` |
| `quests:<uid>` | `public.quest_instances` | `*` | `user_id=eq.<uid>` |

DELETE events cannot be filtered by Realtime and only carry the primary key under RLS, so on any event the client
should refetch upcoming `quest_instances` (e.g. `starts_at >= now - 6h`) and rebuild its toast schedule (FR-11).

## Edge Functions

Base URL: `{SUPABASE_URL}/functions/v1/<name>`. **Every function requires the user's JWT**:
`Authorization: Bearer <access_token>` plus `apikey: <anon key>`. POST bodies are JSON (`Content-Type: application/json`).

### Errors

Any non-2xx response has this body:

```json
{ "error": { "code": "outside_window", "message": "Quest can't be completed right now", "details": { } } }
```

| HTTP | `code` | When |
| --- | --- | --- |
| 400 | `invalid_request` | bad/missing field, constraint violation |
| 401 | `unauthorized` | missing/invalid JWT |
| 403 | `forbidden` | wrong role / not this team's coach |
| 404 | `not_found` | quest/template/team/user not found or not yours |
| 405 | `method_not_allowed` | wrong HTTP method |
| 409 | `conflict` | quest not `scheduled`, already in a team, break already acknowledged, ... |
| 422 | `outside_window` | completion/skip/break outside its time window (`details` on complete-quest: `opens_at`, `closes_at`) |
| 500 | `internal` | unexpected |

### Shared shapes

`Stats` (returned by complete-quest, ack-break, my-stats; all "today/week" values are in the user's time zone):

```json
{
  "total_xp": 640, "level": 4, "level_xp_start": 600, "next_level_xp": 1200,
  "weekly_xp": 210, "day_xp": 85, "streak_days": 9, "streak_bonus_pct": 10,
  "cosmetics": ["frame", "banner"]
}
```

`ScheduleBlock` and `QuestInstance` are full table rows with the columns listed above.

### POST /apply-template (athlete)

Copies a template's blocks into the caller's schedule as editable own blocks (`assigned_by` null), then instances
are generated.

Request: `{ "template_id": "uuid", "replace_existing": false }` (`replace_existing` optional, default `false`:
when `true`, the caller's own unassigned blocks are deleted first; coach-assigned blocks are kept).

Response 200: `{ "template_id": "uuid", "blocks": [ScheduleBlock] }`

### POST /complete-quest (athlete)

Allowed when the quest is the caller's, `status = scheduled`, and `starts_at + 50% duration <= now <= ends_at + 6h`.
Awards are computed server-side and written atomically with the status change.

Request: `{ "quest_id": "uuid" }`

Response 200:

```json
{
  "quest": QuestInstance,
  "xp_awarded": [ { "kind": "quest", "amount": 40 }, { "kind": "streak_bonus", "amount": 4 }, { "kind": "balance_bonus", "amount": 20 } ],
  "xp_total_awarded": 64,
  "stats": Stats
}
```

`xp_awarded` may be shorter or empty when the daily cap (250) is reached. Errors: 404, 409 (not scheduled),
422 `outside_window` with `details.opens_at` / `details.closes_at`.

### POST /skip-quest (athlete)

Allowed for the caller's `scheduled` quest any time up to `ends_at + 6h` (skipping ahead, e.g. sick tomorrow, is allowed).
Gives 0 XP; the quest still counts in the day's total for the streak.

Request: `{ "quest_id": "uuid", "reason": "sick" | "school" | "rest" | "other" }`

Response 200: `{ "quest": QuestInstance }`

### POST /ack-break (athlete)

Acknowledges a health break during a `Game` or `Mechanics` quest: logs a `break` XP event (5 XP, or 0 once the daily
cap is hit; still recorded for the H3 metric). Allowed from `starts_at` to `ends_at + 1h`, quest not skipped/missed,
at most `max(1, floor(duration_min / profiles.break_every_min))` acknowledgements per quest.

Request: `{ "quest_id": "uuid" }` (the play quest the break belongs to, i.e. `BreakSlot.BlockId`'s instance)

Response 200: `{ "quest_id": "uuid", "xp_awarded": [ { "kind": "break", "amount": 5 } ], "xp_total_awarded": 5, "stats": Stats }`

### POST /create-team (coach)

Caller must have `role = coach`, not already coach a team, and not be a team member. One team per coach in the MVP.

Request: `{ "name": "UTA Valorant" }` (1..60 chars)

Response 201: `{ "team": { "id": "uuid", "name": "UTA Valorant", "coach_id": "uuid", "invite_code": "K7QP2M", "created_at": "..." } }`

### POST /join-team (athlete)

Case-insensitive, whitespace-trimmed 6-character code. A user belongs to at most one team; a coach can't join as a member.

Request: `{ "invite_code": "k7qp2m" }`

Response 201: `{ "team": { "id": "uuid", "name": "UTA Valorant", "coach_id": "uuid" }, "joined_at": "..." }`

Errors: 404 bad code, 409 already in a team / caller is a coach.

### POST /assign-template (coach)

Creates coach-locked blocks (`assigned_by = coach`, `source_template_id`, `source_template_block_id`) for the whole
team or one member, then their instances. By default it first deletes the targets' previous coach-assigned blocks
(future scheduled quests are removed; completed history is kept).

Request: `{ "template_id": "uuid", "user_id": "uuid | null", "replace_existing": true }`
(`user_id` omitted/null = whole team; `replace_existing` optional, default `true`)

Response 200:

```json
{ "template_id": "uuid", "team_id": "uuid", "assigned": [ { "user_id": "uuid", "blocks_created": 12 } ], "blocks_created": 12 }
```

Errors: 403 not a coach of a team, 404 user not on team / template, 409 team has no members.

### POST /update-assigned-block (coach)

Edits a coach-assigned block of a team member (C4). Future `scheduled` quests are regenerated; past ones are untouched.
With `apply_to_team: true`, the same change is applied to every team member's block copied from the same template
block (`source_template_block_id`). Set `active: false` to remove an assigned block from the plan.

Request:

```json
{
  "block_id": "uuid",
  "apply_to_team": false,
  "changes": { "title": "...", "category": "Game", "weekday": 3, "start_time": "18:30", "duration_min": 90, "notes": "...", "active": true }
}
```

All `changes` fields are optional; at least one is required. `notes` may be `null`.

Response 200: `{ "blocks": [ScheduleBlock] }`

Errors: 403 not a coach / block not assigned, 404 block not on the coach's team, 400 validation.

### GET /team-week (coach)

Current week (Mon..Sun in the coach's time zone); each athlete's quests are bucketed by their own local date.

Response 200:

```json
{
  "team": { "id": "uuid", "name": "UTA Valorant", "invite_code": "K7QP2M" },
  "week_start": "2026-11-09",
  "dates": ["2026-11-09", "...", "2026-11-15"],
  "athletes": [
    {
      "user_id": "uuid", "display_name": "Alice", "avatar_base": 3, "level": 4,
      "weekly_xp": 210, "streak_days": 9,
      "week_total": 14, "week_completed": 10, "week_completion_pct": 71,
      "days": [
        { "date": "2026-11-09", "weekday": 1, "total": 2, "completed": 2, "skipped": 0, "missed": 0, "scheduled": 0, "completion_pct": 100 }
      ]
    }
  ],
  "leaderboard": [LeaderboardEntry]
}
```

`completion_pct` / `week_completion_pct` are integers 0..100, or `null` when there are no quests. `days` always has 7 entries.
`total` includes still-`scheduled` (future) quests.

### GET /leaderboard (team member or coach)

Weekly XP per team member (each member's week resets Monday 00:00 in their own time zone). The coach is not ranked.

Response 200:

```json
{
  "team": { "id": "uuid", "name": "UTA Valorant" },
  "entries": [ { "rank": 1, "user_id": "uuid", "display_name": "Alice", "avatar_base": 3, "level": 4, "weekly_xp": 210, "streak_days": 9 } ]
}
```

Sorted by `weekly_xp` desc, then `display_name`; ties share a rank (1, 2, 2, 4). Errors: 404 not on a team.

### GET /my-stats (any user)

Response 200: `{ "stats": Stats }` (profile screen: level bar, streak, cosmetics, A4/A5).

## Gamification rules (server-authoritative, `functions/_shared/xp.ts`)

- XP per 30 min, prorated, rounded half up: Physical 15, Mechanics 12, Review 12, Game 10. Recovery 5 flat. Break ack 5.
- Streak bonus `+10%` per full 7-day streak, max `+30%`, applied to the quest's base XP (rounded half up), not to the balance bonus.
- Balance bonus `+20` once per local day when the day has a completed Game or Mechanics quest and a completed Physical quest.
- Daily cap 250 XP per local day (of the quest), applied to the total in order quest, streak bonus, balance bonus.
- Streak: a day counts at >= 70% completed (skipped, missed and still-scheduled quests count against it); days without
  quests are skipped; an unfinished today never breaks the streak but counts once it reaches 70%. History window: 90 days.
- Levels: cumulative XP for level n is `50 n (n - 1)`; cosmetics unlock at levels 2 (frame), 4 (banner), 6 (badge).

## Development

Tests (Deno; no install needed):

```sh
cd supabase/functions
npx deno test _shared/xp_test.ts
npx deno check */index.ts
```

Local stack (requires Docker and the Supabase CLI, e.g. `npx supabase`):

```sh
npx supabase start            # applies migrations, prints API URL and anon/service keys
npx supabase functions serve  # serves all functions at http://127.0.0.1:54321/functions/v1/*
```

For Discord locally, set `SUPABASE_AUTH_EXTERNAL_DISCORD_CLIENT_ID` and `SUPABASE_AUTH_EXTERNAL_DISCORD_SECRET`
in the environment (or `supabase/.env`) before `supabase start`, and add
`http://127.0.0.1:54321/auth/v1/callback` as a redirect in the Discord developer portal.

## Deploy to a hosted project

```sh
npx supabase login
npx supabase link --project-ref <project-ref>
npx supabase db push                  # runs all migrations, incl. pg_cron schedule and seed templates
npx supabase functions deploy         # deploys every function folder (verify_jwt = true from config.toml)
```

Then in the dashboard:

1. Authentication > Sign In / Providers > Discord: enable, paste the Discord client id and secret, and add
   `https://<project-ref>.supabase.co/auth/v1/callback` as a redirect URI in the Discord developer portal.
   (CLI alternative: `npx supabase config push` with the two env vars set.)
2. Authentication > URL Configuration: add `http://127.0.0.1:*` and `http://127.0.0.1:*/**` to the redirect allow list.
3. Integrations > Cron: confirm the `generate-quest-instances` job exists (pg_cron is enabled by the migration).

`SUPABASE_URL` and `SUPABASE_SERVICE_ROLE_KEY` are provided to Edge Functions automatically; no function secrets are needed.
