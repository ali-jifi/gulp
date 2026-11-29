# TimeQuest Supabase backend

This file is the contract between the backend and the WinUI client. All JSON field names are **snake_case**.
All timestamps are ISO 8601 UTC (`timestamptz`). Dates (`local_date`, `week_start`) are `YYYY-MM-DD` in the
**owner's** local time zone (`profiles.timezone`, an IANA id).

```
supabase/
  config.toml                 local stack config (Discord OAuth, loopback redirects)
  migrations/                 schema, RLS, quest generation + pg_cron, XP functions, seed templates, AI scheduling
  functions/_shared/          cors, http helpers, service-role client, auth, xp.ts rules (+ xp_test.ts)
                              AI scheduling: onboarding.ts (questionnaire), schedule.ts (validators), review.ts
                              (weekly stats/flags), guidelines.ts, prompts.ts, llm.ts (Cerebras), planner.ts, proposals.ts
                              Social: social.ts, seasons.ts, rewards.ts (pure rules + tests), cosmetics.ts (cards,
                              grants, per-player settlement), team.ts (team settlement)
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
| `effort_rating` | `too_easy`, `just_right`, `too_hard` |
| `proposal_kind` | `initial`, `adaptive` |
| `proposal_status` | `pending`, `accepted`, `rejected`, `superseded`, `failed` |
| `team_role` | `member`, `captain`, `assistant` (the owner is `teams.coach_id`, reported as `owner`) |
| `team_goal_kind` | `team_xp`, `avg_completion` |
| `h2h_metric` | `xp`, `physical_minutes`, `completion` |
| `h2h_status` | `pending`, `active`, `declined`, `cancelled`, `expired`, `completed` |
| `team_challenge_kind` | `break_acks`, `balance_days`, `physical_minutes`, `completion`, `perfect_days`, `streak` |
| `coin_kind` | `challenge_win`, `challenge_tie`, `team_goal`, `team_challenge`, `achievement`, `season`, `purchase` |
| `cosmetic_slot` | `frame`, `banner`, `badge`, `title` |
| `cosmetic_source` | `level`, `achievement`, `shop`, `season`, `default` |
| `season_tier` | `bronze`, `silver`, `gold`, `platinum`, `diamond` |

## Auth

- Email/password: `signUp` with `options.data = { role, display_name, timezone, avatar_base }`. A trigger creates the
  `profiles` row from that metadata (defaults: `athlete`, email local part, `UTC`, `1`; invalid time zones fall back to `UTC`).
- Discord: OAuth with PKCE through the system browser, redirect to `http://127.0.0.1:<port>/...` (allowed by
  `additional_redirect_urls`). Discord sign-ups get role `athlete` and the Discord global name; during onboarding the
  client updates `timezone` / `avatar_base` directly and changes the role with `team-action` `set_account_role`.

## Direct table access (PostgREST, under RLS)

The client uses the user's JWT. Everything not listed here is read-only or not visible.

| Relation | Read | Write | Columns |
| --- | --- | --- | --- |
| `profiles` | own row | update own row **except `role` and `equipped_*`** (column grants; use `team-action` / `cosmetics-action`) | `id, display_name, role, timezone, avatar_base (int 1..6), break_every_min (30..120, default 60), break_len_min (1..30, default 10), daily_screen_cap_min (30..1440, default 480), reminder_lead_min (0..60, default 10), created_at, equipped_frame / equipped_banner / equipped_badge / equipped_title (cosmetic item id or null)` |
| `schedule_blocks` | own rows | insert/update/delete own rows **with `assigned_by` null** | `id, user_id, title (1..80), category, weekday (1..7, 1=Mon, ISO), start_time ("HH:MM:SS", local), duration_min (15..240), notes (<=2000, nullable), assigned_by (null = own block, not null = coach-locked), source_template_id, source_template_block_id, active, created_at, updated_at`. A block may not run past local midnight (`start + duration <= 24:00`). On insert, set `user_id` to the caller and leave `assigned_by` null. |
| `quest_instances` | own rows (coach: also team members') | none (use Edge Functions) | `id, block_id (nullable: block deleted), user_id, title, category, local_date, starts_at, ends_at, status, completed_at, skip_reason, created_at` |
| `xp_events` | own rows | none | `id, user_id, quest_id, amount (>= 0), kind, local_date, created_at` |
| `templates` | seed templates | none | `id, name, description, target_hours_week, created_by, is_seed, created_at` |
| `template_blocks` | blocks of visible templates | none | `id, template_id, title, category, weekday, start_time, duration_min` |
| `teams` | own team (as coach or member) | coach may update `name` | `id, name, coach_id, invite_code, created_at` |
| `team_members` | rows of own team | delete own row (leave team); coach may delete members (prefer `team-action`) | `team_id, user_id, joined_at, team_role` |
| `announcements` | own team (members + owner) | none (`team-action`) | `id, team_id, author_id, body (1..280), created_at` |
| `team_goals`, `team_challenges`, `h2h_challenges`, `team_podiums` | own team | none | see `20261121000001_social.sql` |
| `cosmetic_items`, `achievements` | all (catalog) | none | see `20261121000001_social.sql` |
| `user_cosmetics`, `user_achievements`, `season_results`, `coin_events` | own rows | none | see `20261121000001_social.sql` |
| `quest_feedback` | own rows | insert/update own rows (upsert on `quest_id`); no delete | `quest_id (pk, own quest with status completed), user_id (= caller), effort, energy (1..5), performance (1..5, nullable; only allowed on Game/Mechanics/Review quests), note (<=500, nullable), created_at` |
| `weekly_checkins` | own rows | insert/update/delete own rows (upsert on `user_id,week_start`) | `user_id, week_start (local Monday), fatigue (1..5), soreness (1..5), soreness_areas (text[] of wrists, hands, back, neck, shoulders, eyes, other; default {}), satisfaction (1..5), created_at, updated_at` |
| `sleep_logs` | own rows | insert/update/delete own rows (upsert on `user_id,local_date`) | `user_id, local_date (local date of waking up), bed_at, wake_at (timestamptz; wake after bed, at most 16 h), quality (1..5, nullable), created_at` |
| `onboarding_answers` | own row | none (written by `generate-schedule`) | `user_id, answers (OnboardingAnswers), version, updated_at` |
| `schedule_proposals` | own rows | none (Edge Functions) | `id, user_id, kind, status, week_start, input_snapshot, proposed_blocks, changes, accepted_change_indexes, summary, model, error, created_at, decided_at` |

`schedule_blocks` also has `source_proposal_id` (uuid, nullable): the AI proposal that created/last modified the block.
Coaches can't read any of the five tables above (questionnaire and health data are owner-only); `coach_team_blocks` does
not expose `source_proposal_id`.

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
| `announcements:<team_id>` | `public.announcements` | `INSERT` | `team_id=eq.<team_id>` (members + owner; toast when `author_id` isn't self) |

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
| 409 | `conflict` | quest not `scheduled`, already in a team, break already acknowledged, proposal no longer pending/fitting, ... |
| 409 | `onboarding_required` | propose-adaptation before the questionnaire was submitted |
| 422 | `outside_window` | completion/skip/break outside its time window (`details` on complete-quest: `opens_at`, `closes_at`) |
| 429 | `rate_limited` | more than 5 schedule generations (generate-schedule + propose-adaptation, incl. failed ones) in 24 h |
| 500 | `internal` | unexpected |
| 502 | `llm_invalid_output` | the model's schedule failed validation twice (`details.errors`); fall back to seed templates |
| 503 | `llm_unavailable` | Cerebras unreachable, rate-limited, timed out, or `CEREBRAS_API_KEY` not set; fall back to seed templates |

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

## AI schedules (onboarding questionnaire, weekly review, adaptive proposals)

The LLM (Cerebras Inference) only **proposes**; the server validates every block and nothing changes the schedule
until the user accepts. Every proposal row is kept as pilot data (compare adherence of AI vs template schedules via
`schedule_blocks.source_proposal_id` / `source_template_id`). Any role may use these (a coach can have a personal schedule).

**Privacy:** the questionnaire answers (incl. sleep times and pain areas), the weekly review (incl. sleep, energy,
fatigue/soreness check-ins) and the user's block titles/times are sent to Cerebras (api.cerebras.ai) to generate
proposals. No name, email or user id is sent. Tell pilot participants before they use this feature.

### Shared shapes

`OnboardingAnswers`:

```json
{
  "main_game": "Valorant",                  // 1..60 chars
  "role": "Duelist",                        // 1..40 chars
  "competitive_level": "collegiate",        // casual | ranked | collegiate | semi_pro | pro
  "goal": "Reach Immortal by March",        // 1..300 chars
  "upcoming_event_date": "2026-12-05",      // YYYY-MM-DD or null
  "available_minutes_per_day": [120, 120, 90, 120, 60, 240, 180],  // exactly 7 ints 0..1440, Mon..Sun, all TimeQuest blocks
  "busy_windows": [ { "weekday": 1, "start": "09:00", "end": "15:00" } ],  // local, same day, end may be "24:00"; <= 70
  "preferred_times": ["evening"],           // subset of morning | afternoon | evening | night
  "sleep": { "bed": "23:30", "wake": "07:30" },  // local HH:MM, may cross midnight
  "physical_activity_level": "light",       // none | light | moderate | high
  "problem_areas": ["wrists", "eyes"],      // subset of wrists | back | neck | eyes | none ("none" is dropped if combined)
  "weakest_area": "mechanics",              // mechanics | game_sense | consistency | tilt | communication
  "break_preference": "short_frequent"      // short_frequent | long_rare
}
```

`ProposedBlock`: `{ "title", "category", "weekday", "start_time": "HH:MM", "duration_min", "rationale", "guideline_ids": ["who_aerobic"] }`

`Change` (adaptive):

```json
{
  "action": "modify",                       // add | remove | modify
  "block_id": "uuid",                       // null for add
  "before": { "id": "uuid", "title": "...", "category": "Game", "weekday": 1, "start_time": "18:00", "duration_min": 90 },  // null for add
  "after": { "title": "...", "category": "Game", "weekday": 1, "start_time": "19:00", "duration_min": 60 },                 // null for remove
  "reason": "One sentence.",
  "guideline_ids": ["deliberate_practice"]
}
```

`Guideline`: `{ "id", "statement", "source" }` (responses include the guidelines cited by the proposal).

**Validation rules** (server-side, `_shared/schedule.ts`): category enum; weekday 1..7; `start_time` HH:MM on a 15-min
boundary; duration 15..240 in steps of 15; ends by midnight; no overlap with sleep, with the 30 min before bed for
Game/Mechanics/Review, or with busy windows; no overlaps with each other or with coach-assigned blocks; per day, own
minutes <= `available_minutes_per_day` minus coach-assigned minutes; per day, Game+Mechanics+Review minutes (incl.
coach blocks) <= `profiles.daily_screen_cap_min`; the week has at least one Physical and one Recovery block; <= 35 blocks.
Invalid model output is re-prompted once with the errors; then `llm_invalid_output`. Unknown guideline ids are dropped.
Adaptive proposals may keep problems the current week already has, but may not add new ones or touch coach blocks.

### POST /generate-schedule

Validates and saves the questionnaire (saved even if generation then fails), generates a week with the LLM, and stores a
`pending` `initial` proposal (any older pending proposal of the user becomes `superseded`). Coach-assigned blocks are
kept as fixed constraints. Takes a few seconds to ~1 minute.

Request: `{ "answers": OnboardingAnswers }`

Response 200:

```json
{
  "proposal_id": "uuid", "kind": "initial", "summary": "Plain-language summary...",
  "blocks": [ProposedBlock], "guidelines": [Guideline], "model": "qwen-3.8-27b", "created_at": "..."
}
```

Errors: 400 `invalid_request` (`details.errors`: list of field problems), 429, 502, 503.

### GET /weekly-review?week_start=YYYY-MM-DD

Deterministic stats for one local Mon..Sun week (`week_start` optional, any date is normalized to its Monday; default =
the last completed week; future weeks are 400). Rates are integers 0..100 or `null`; averages have 1 decimal or `null`.

Response 200: `{ "review": WeeklyReview }`

```json
{
  "week_start": "2026-11-09", "week_end": "2026-11-15",
  "completion": { "total": 14, "completed": 9, "skipped": 2, "missed": 2, "scheduled": 1, "rate": 64 },
  "by_category": [ { "category": "Game", "total": 4, "completed": 3, "rate": 75, "planned_min": 360, "completed_min": 270 } ],
  "screen_min_completed": 420,
  "break_ack": { "expected": 6, "acknowledged": 4, "rate": 67 },
  "feedback": { "count": 7, "avg_energy": 3.4, "avg_performance": 3.0, "effort": { "too_easy": 1, "just_right": 5, "too_hard": 1 } },
  "sleep": { "nights": 5, "avg_duration_min": 402.5, "avg_quality": 3.2 },
  "checkin": { "fatigue": 3, "soreness": 2, "soreness_areas": ["wrists"], "satisfaction": 4 },
  "most_skipped_blocks": [ { "block_id": "uuid", "title": "Morning workout", "category": "Physical", "skipped": 1, "missed": 1 } ],
  "skips_by_time_of_day": { "morning": 2, "afternoon": 0, "evening": 1, "night": 1 },
  "skip_reasons": { "sick": 0, "school": 2, "rest": 0, "other": 0 },
  "streak_days": 4,
  "deltas": { "completion_rate": -6, "screen_min_completed": 90, "avg_energy": -0.6, "avg_sleep_min": -35, "fatigue": 1, "soreness": 0, "satisfaction": -1 },
  "flags": [ { "code": "block_too_hard_or_badly_timed", "block_id": "uuid", "title": "Morning workout", "detail": "skipped or missed 2 of the last 3 times" } ]
}
```

`checkin` is `null` without a check-in; `by_category` always has the 5 categories; `deltas` = this week minus the
previous week (`null` when either side is missing). Time-of-day buckets (local): morning 05-12, afternoon 12-17,
evening 17-22, night 22-05. Break `expected` = sum over completed Game/Mechanics quests of
`max(1, floor(duration / break_every_min))`.

Flags (`code`): `burnout_risk` (screen minutes up >= 10% and >= 30 min while avg energy fell >= 0.5 or avg sleep fell
>= 30 min; or check-in fatigue/soreness >= 4), `block_too_hard_or_badly_timed` (a block of this week skipped/missed in
>= 2 of its last 3 finished occurrences), `block_too_easy` (completed and rated `too_easy` in >= 2 of its last 3),
`low_recovery` (avg sleep < 7 h over >= 3 logged nights, Recovery completion < 50% of >= 2, or break ack < 50% of >= 2).

### POST /propose-adaptation

Builds the weekly review, the current schedule (own blocks + coach-assigned blocks marked locked) and the questionnaire,
asks the LLM for changes, validates them, and stores a `pending` `adaptive` proposal for the reviewed week. If a pending
adaptive proposal for that week already exists it is returned (`existing: true`) without calling the LLM or counting
toward the rate limit. A new proposal supersedes any other pending proposal (one pending per user).

Request: `{}` or `{ "week_start": "YYYY-MM-DD" }` (the reviewed week; default the last completed week; must be a past week)

Response 200:

```json
{
  "proposal_id": "uuid", "kind": "adaptive", "week_start": "2026-11-09",
  "summary": "Plain-language summary of last week and the changes...",
  "changes": [Change],
  "blocks": [ { "id": "uuid | null (new)", "title": "...", "category": "Game", "weekday": 1, "start_time": "19:00", "duration_min": 60 } ],
  "review": WeeklyReview, "guidelines": [Guideline], "model": "qwen-3.8-27b", "created_at": "...", "existing": false
}
```

`blocks` is the user's own week after applying all changes (preview). `changes` may be empty. Errors: 400, 409
`onboarding_required`, 429, 502, 503.

### POST /respond-proposal

Request: `{ "proposal_id": "uuid", "decision": "accept" | "reject", "accepted_change_indexes": [0, 2] }`
(`accepted_change_indexes` only for adaptive proposals, optional = all changes; `[]` accepts none).

On accept the proposal is re-validated against the current schedule, then applied atomically by
`apply_schedule_proposal` (service role only):

- `initial`: the user's own unassigned blocks are deactivated (`active = false`, kept for history) and the proposed
  blocks are inserted with `source_proposal_id`.
- `adaptive`: only the chosen changes are applied to own unassigned blocks (remove = deactivate; modify/add set
  `source_proposal_id`). Coach-assigned blocks are never touched.

Future `scheduled` quests are regenerated by the block triggers; completed/skipped/missed quests are untouched.

Response 200: `{ "proposal": { "id": "uuid", "status": "accepted", "accepted_change_indexes": [0, 2] }, "blocks": [ScheduleBlock] }`
(`blocks` = all active blocks of the caller, own and assigned.)

Errors: 400 bad decision/indexes, 404 not found/not yours, 409 `conflict` when the proposal is not `pending` or no longer
fits (a referenced block was deleted or edited after the proposal, coach blocks moved into the way; `details.errors`).

## Team, competition and cosmetics

Rules: `.claude/social-contract.md`. Pure logic in `_shared/social.ts`, `seasons.ts`, `rewards.ts` (tested).

**Team roles.** The owner (`teams.coach_id`) can do everything. Assistants may also use `team-week`, `assign-template`
and `update-assigned-block`, set the goal, post/delete announcements and set the team challenge. Captains (max 1) may
post announcements and set the team challenge. Removing/leaving deactivates the member's coach-assigned blocks
(`team_members` delete trigger), which removes their future scheduled quests.

**Coins.** Balance = `floor(total_xp / 10) + sum(coin_events.amount)`. Purchases are negative events written by
`buy_item` under the per-user advisory lock, so the balance never goes below 0. Grants are idempotent via unique
`(user_id, kind, ref)`.

**Lazy settlement (no cron).** `team-hub` and `cosmetics` settle the caller's team: h2h challenges (pending ->
`expired`, active -> `completed`; winner +40, tie +15 each), the weekly team challenge (top scorer(s) with a score > 0,
+30), unsettled team goals (+50 to each member when reached; the current week's goal is also checked live) and last
week's podium (top 3 of the XP board with XP > 0, stored for achievements). A week is settled once
`now >= week_start + 7 d + 18 h UTC` (over in UTC-12, plus the 6 h completion grace). For the caller they also settle
ended seasons (month in the player's time zone, after the 6 h grace: season frame + 0/25/50/100/200 coins), default and
level items, and achievements (coins + reward item). Every endpoint that returns cards grants default/level items.
Newly granted items auto-equip into empty slots. Each coin grant carries a notice, returned once in `notices`.

### Shared shapes

`PlayerCard`:

```json
{ "user_id": "uuid", "display_name": "bali", "avatar_base": 3, "level": 7,
  "frame": { "id": "frame_laurel", "art": { "style": "laurel", "colors": ["#C9A227", "#8A6D12"] } },
  "banner": null, "badge": null,
  "title": { "id": "title_grinder", "art": { "style": "gold", "colors": ["#C9A227"], "text": "Grinder" } },
  "season_tier": "gold", "team_role": "captain" }
```

`team_role` is `owner | assistant | captain | member`, or `null` (not on a team / no longer on it). `season_tier` is the
live tier of the current month. Existing endpoints now also return `card`: each `leaderboard` entry, each `team-week`
athlete and leaderboard entry, and `my-stats` (`{ "stats": Stats, "card": PlayerCard }`). `team-week.team.invite_code`
is `null` for assistants.

### GET /team-hub (team member or owner)

Response 200 (404 `not_found` when not on a team):

```json
{
  "team": { "id": "uuid", "name": "UTA Valorant", "invite_code": "K7QP2M" },  // invite_code null unless owner
  "my_team_role": "owner",
  "week_start": "2026-11-16",                                                // owner's local Monday
  "members": [ PlayerCard + { "joined_at": "..." } ],                        // excludes the owner
  "owner": PlayerCard,
  "goal": { "kind": "team_xp", "target": 2000, "progress": 1240, "achieved_at": null },  // or null
  "announcements": [ { "id": "uuid", "author": PlayerCard, "body": "...", "created_at": "...", "can_delete": true } ],
  "team_challenge": { "kind": "break_acks", "label": "Most break acknowledgements", "set_by": null,
                      "can_change": true, "standings": [ { "rank": 1, "player": PlayerCard, "score": 12 } ] },
  "challenges": [ { "id": "uuid", "challenger": PlayerCard, "opponent": PlayerCard, "metric": "xp", "status": "active",
                    "week_start": "2026-11-16", "challenger_score": 120, "opponent_score": 95, "winner_id": null,
                    "can_accept": false, "can_cancel": false } ],
  "leaderboards": { "xp": [Row], "completion": [Row], "physical": [Row], "mechanics": [Row], "game": [Row],
                    "review": [Row], "recovery": [Row] },
  "last_week_podium": [ { "rank": 1, "player": PlayerCard, "score": 640 } ],
  "notices": [ "You won your challenge vs bali (+40 coins)" ]
}
```

`Row` = `{ "rank", "player": PlayerCard, "score", "streak_days" }`: members only, each in their own current week, desc,
ties share a rank (1, 1, 3). Scores: xp = weekly XP, completion = integer % (0 without quests), category boards =
completed minutes. `challenges` = the caller's, this week and the 2 weeks before; scores are live for this week's
pending/active ones, stored once settled, otherwise `null`. Team challenge standings and h2h scores use the team week on
each player's local dates. Goal `avg_completion` = rounded mean over the members that have quests that week.

### POST /team-action

Request `{ "action": "...", ... }`; response `{ "ok": true, ... }`. Errors 400 (bad field/action), 403 (team role),
404 (not on a team / unknown user, challenge, announcement), 409.

| `action` | Body | Who / rules | Extra response |
| --- | --- | --- | --- |
| `remove_member` | `user_id` | owner | |
| `leave` | | member/captain/assistant (owner: 409) | |
| `regenerate_code` | | owner | `invite_code` |
| `set_team_role` | `user_id`, `team_role` (`member`/`captain`/`assistant`) | owner; a new captain demotes the old one | |
| `set_goal` | `kind`, `target` (team_xp 100..100000, avg_completion 10..100) | owner/assistant; 409 once achieved | |
| `post_announcement` | `body` (1..280) | owner/assistant/captain | `announcement` (as in team-hub) |
| `delete_announcement` | `announcement_id` | author or owner/assistant | |
| `set_team_challenge` | `kind` | owner/assistant/captain, Mon-Tue in the owner's time zone (else 409) | |
| `challenge_create` | `opponent_id`, `metric` | member vs another member (owner excluded); 409 if the pair already has an open challenge this week or the caller has 3 open ones | `challenge` |
| `challenge_respond` | `challenge_id`, `accept` (bool) | opponent; pending, this week | `challenge` |
| `challenge_cancel` | `challenge_id` | challenger; pending, this week | `challenge` |
| `set_account_role` | `role` (`athlete`/`coach`) | only when on no team and owning none (else 409) | |

### GET /cosmetics (any user)

```json
{
  "coins": 340,
  "equipped": { "frame": "frame_laurel", "banner": null, "badge": "badge_bolt", "title": "title_rookie" },
  "items": [ { "id": "frame_laurel", "slot": "frame", "name": "Laurel", "description": "...", "source": "level",
               "art": { "style": "laurel", "colors": ["#C9A227", "#8A6D12"] }, "owned": true, "unlock_level": 7,
               "price": null, "achievement_id": null } ],
  "achievements": [ { "id": "streak_7", "name": "On a roll", "description": "Reach a 7-day streak", "coins": 30,
                      "reward_item_id": "badge_bolt", "earned_at": null, "progress": { "current": 4, "target": 7 } } ],
  "season": { "id": "2026-11", "qualifying_days": 9, "tier": "silver", "next_tier": "gold", "days_to_next": 5,
              "ends_on": "2026-11-30" },
  "past_seasons": [ { "id": "2026-10", "tier": "gold", "qualifying_days": 15 } ],
  "card": PlayerCard,
  "notices": [ "Achievement unlocked: On a roll (+30 coins)" ]
}
```

`items` is the whole catalog (47 items) in display order. `next_tier` / `days_to_next` are `null` at diamond. Earned
achievements report `current = target`. Season tiers by qualifying days (>= 1 quest, >= 70% completed): bronze 0-7,
silver 8-13, gold 14-19, platinum 20-25, diamond 26+.

### POST /cosmetics-action

- `{ "action": "buy", "item_id": "frame_neon" }` -> `{ "ok": true, "coins": 220 }`. 404 unknown item; 409 `conflict`
  (already owned / not a shop item); 409 `insufficient_coins`.
- `{ "action": "equip", "slot": "frame", "item_id": "frame_neon" }` (`item_id` may be `null` to clear the slot) ->
  `{ "ok": true, "equipped": { "frame": "...", "banner": null, "badge": null, "title": "..." } }`. 400 slot mismatch;
  404 unknown item; 409 not owned.

## Gamification rules (server-authoritative, `functions/_shared/xp.ts`)

- XP per 30 min, prorated, rounded half up: Physical 15, Mechanics 12, Review 12, Game 10. Recovery 5 flat. Break ack 5.
- Streak bonus `+10%` per full 7-day streak, max `+30%`, applied to the quest's base XP (rounded half up), not to the balance bonus.
- Balance bonus `+20` once per local day when the day has a completed Game or Mechanics quest and a completed Physical quest.
- Daily cap 250 XP per local day (of the quest), applied to the total in order quest, streak bonus, balance bonus.
- Streak: a day counts at >= 70% completed (skipped, missed and still-scheduled quests count against it); days without
  quests are skipped; an unfinished today never breaks the streak but counts once it reaches 70%. History window: 90 days.
- Levels: cumulative XP for level n is `50 n (n - 1)`; `Stats.cosmetics` still lists the slots unlocked at levels
  2 (frame), 4 (banner), 6 (badge); the actual items come from the cosmetics catalog (see above).

## Development

Tests (Deno; no install needed):

```sh
cd supabase/functions
npx deno test _shared/                 # xp, schedule validators, weekly review, planner (mock LLM), llm client (mock fetch)
npx deno check */index.ts
npx deno lint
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
npx supabase db push --remote         # runs all migrations, incl. pg_cron schedule and seed templates
                                      # (CLI v3 targets the local stack unless --remote; add --dry-run to preview)
npx supabase secrets set CEREBRAS_API_KEY=<key> CEREBRAS_MODEL=qwen-3.8-27b
npx supabase functions deploy         # deploys every function folder (verify_jwt = true from config.toml)
```

AI schedule secrets (Edge Function env): `CEREBRAS_API_KEY` (required, from cloud.cerebras.ai), `CEREBRAS_MODEL`
(optional, default `qwen-3.8-27b`; `gpt-oss-120b` also supports strict JSON schema but its free-tier limit is 5
requests/min), `CEREBRAS_REASONING_EFFORT` (optional, default `medium`). Without the key, the AI endpoints return
503 `llm_unavailable` and everything else works. For local `functions serve`, put them in `supabase/functions/.env`.

Then in the dashboard:

1. Authentication > Sign In / Providers > Discord: enable, paste the Discord client id and secret, and add
   `https://<project-ref>.supabase.co/auth/v1/callback` as a redirect URI in the Discord developer portal.
   (CLI alternative: `npx supabase config push` with the two env vars set.)
2. Authentication > URL Configuration: add `http://127.0.0.1:*` and `http://127.0.0.1:*/**` to the redirect allow list.
3. Integrations > Cron: confirm the `generate-quest-instances` job exists (pg_cron is enabled by the migration).

`SUPABASE_URL` and `SUPABASE_SERVICE_ROLE_KEY` are provided to Edge Functions automatically; only the Cerebras secrets
above must be set.
