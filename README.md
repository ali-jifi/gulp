# gulp
Gulp group project for Esports

TimeQuest is a desktop app where esports athletes build weekly training schedules, from templates or from scratch, that mix game practice, physical training and health breaks, then earn XP for an avatar each time they complete a session. Coaches can assign plans to their team and track who follows them, and the MVP will test whether this gamified structure improves training adherence over athletes’ current unstructured routines.

## How it works

A native Windows client (WinUI 3, .NET 10) on a Supabase backend. The client reads and writes only its own rows under Row Level Security. Anything that awards XP or touches another user goes through an Edge Function.

**Flow:** the user plans weekly blocks, the backend turns them into dated quests, the client schedules reminders, the user completes quests, and the backend awards XP.

```
TimeQuest.sln
src/TimeQuest.Core/          Shared rules library (models, XP, levels, streaks, scheduling)
src/TimeQuest.App/           WinUI 3 app (frontend)
tests/TimeQuest.Core.Tests/  xUnit tests for Core
supabase/                    Postgres, RLS, seed templates, Edge Functions (backend)
```

## Frontend (`src/TimeQuest.App`, `src/TimeQuest.Core`)

- **Stack:**
  - WinUI 3 (Windows App SDK) on .NET 10.
  - MVVM with CommunityToolkit.Mvvm, and Microsoft.Extensions.Hosting for dependency injection.
  - Supabase access sits behind service interfaces (auth, schedule, quests, teams, templates, profile).
- **Screens:** sign in, onboarding, week view (home), quest detail, weekly review, AI proposal review, questionnaire, profile, team, template gallery.
- **Week view:** a custom grid control with click-to-create, drag to move and drag to resize, snapping to 15 minutes.
  - Blocks are colored by category.
  - Overlap and screen-time warnings come from `ScheduleValidator`.
  - Coach-assigned blocks are locked.
  - On narrow windows the grid keeps a minimum column width (scrolling sideways if needed), today's quests move below it, and the task pane can be collapsed.
- **AI schedules:** onboarding offers a short questionnaire (game and goal, daily time, busy times, sleep, health, breaks) instead of a template; picking a template or starting blank still works.
  - The proposed week is shown by day with each block's rationale and a "Why?" list of the guidelines it cites. Accept, regenerate, or fall back to templates.
  - The Review page shows the week's completion, time, breaks, skips, ratings, sleep and check-in, with deltas and warnings (burnout risk first), and can ask for adaptive changes you accept one by one.
  - Quest detail shows why an AI block exists. Answers are sent to the AI provider without name or email, and coaches can't see them.
- **Tracking:** an optional rating after completing a quest (effort, energy, performance, note), a daily sleep prompt and a weekly check-in (fatigue, soreness, satisfaction). All are editable later.
- **Reminders:** `ReminderPlanner` plans quest-start and break reminders for the next 48 hours, and they're scheduled as Windows toasts that fire with the app closed.
  - Toasts have Start and Snooze 10 min actions.
  - They're rebuilt on launch, after any edit, and on Realtime events (for example, when a coach changes the plan).
  - While the app is open, reminders also show as an in-app banner.
- **Auth:** Supabase email/password, or Discord OAuth through the system browser with a loopback redirect (PKCE). The session is stored encrypted with DPAPI.
- **Team:** XP-style tabs for Overview (weekly team goal, announcements with live Realtime banners and toasts, weekly team challenge), Completion grid (owner and assistants), Leaderboards (XP, completion and category boards plus last week's podium), Challenges (head-to-head: send, accept or decline, live scores, history) and Roster (captain/assistant roles, remove, new invite code, leave). Results from settled weeks show as notices.
- **Locker:** coin balance, an equipped preview, frames, banners, badges and titles to buy or equip (locked items say how to unlock them), achievements with progress, and the monthly season tier. Cosmetics are drawn in code from each item's art spec; a player card (avatar, name, title, season tier, team role) appears on leaderboards, the roster, the task pane and the profile.
- **Offline:** a SQLite cache (Microsoft.Data.Sqlite) keeps the week view and reminders working without a connection. AI, review and tracking features need the network and are disabled with a note while offline.
- **Background:** a system tray icon (H.NotifyIcon) and optional launch at startup.
- **Analytics:** pilot metrics go to PostHog when a key is configured; otherwise nothing is sent.
- **TimeQuest.Core:** a dependency-free library of models and rules: leveling, XP preview, streaks, seasons, coins, team permissions and social validation, completion window, quest generation, break and reminder scheduling, schedule validation, questionnaire validation, prompt timing, sleep times and proposal matching. It is unit tested with xUnit and reusable by a future mobile client.

## Backend (`supabase/`)

- **Database:** Postgres with 8 tables: `profiles`, `teams`, `team_members`, `templates`, `template_blocks`, `schedule_blocks`, `quest_instances`, `xp_events`.
  - Times are stored in UTC.
  - Block start times are local to the user's time zone.
- **Quest generation:** `generate_quest_instances` turns active blocks into dated quests and keeps them 14 days ahead.
  - It runs daily at 03:00 UTC through pg_cron, and from a trigger whenever a block or the user's time zone changes.
  - Edits only affect future quests.
  - Quests left unfinished 6 hours after they end are marked missed.
- **XP ledger:** `xp_events` is append-only. Level, weekly XP, streak and leaderboard are views over it, and only server functions can insert into it.
- **Row Level Security:**
  - Users access only their own rows.
  - Coaches can read their team's quests and blocks, but not the notes on athletes' own (unassigned) blocks.
  - Athletes can't edit or delete coach-assigned blocks.
- **Edge Functions (Deno):**
  - Athlete: `apply-template`, `complete-quest`, `skip-quest`, `ack-break`, `join-team`.
  - Coach: `create-team`, `assign-template`, `update-assigned-block`, `team-week`.
  - Any member: `leaderboard`, `my-stats`.
  - XP writes run in one transaction through service-role-only Postgres functions.
- **Realtime:** clients subscribe to their own `schedule_blocks` and `quest_instances` so coach edits arrive live.
- **Seed templates:** Ranked Grind (20 h/wk), Mechanics Focus (15 h/wk), Tournament Prep (25 h/wk), Balanced Athlete (12 h/wk).

Full API contract (request and response JSON, error shape, deploy steps): [supabase/README.md](supabase/README.md).

## Gamification rules

The server, in `supabase/functions/_shared/xp.ts`, is authoritative. `TimeQuest.Core` mirrors the same rules for XP previews in the app.

- **XP per 30 minutes:** Physical 15, Mechanics 12, Review 12, Game 10. Partial blocks are prorated and rounded half up.
- **Recovery blocks and acknowledged breaks:** 5 XP flat.
- **Balance bonus:** +20 XP once per day that has a Game or Mechanics quest and a Physical quest completed.
- **Streak:** a day counts when at least 70% of its quests are completed. Each full 7-day streak adds 10% to a quest's base XP, up to 30%.
- **Daily cap:** 250 XP.
- **Completion window:** a quest can be completed once 50% of its duration has passed, and up to 6 hours after it ends.
- **Levels:** reaching level n takes `50·n·(n−1)` XP in total. A frame, banner and badge unlock at levels 2, 4 and 6.

## Setup

1. Install the .NET 10 SDK.
2. Copy `src/TimeQuest.App/appsettings.local.example.json` to `appsettings.local.json` and fill in your Supabase URL and anon key. This file is gitignored.
3. Deploy the backend by following [supabase/README.md](supabase/README.md): link the project, push the migrations, deploy the functions and set the Discord OAuth secrets.
4. Build and test with `dotnet build TimeQuest.sln` and `dotnet test`.
5. Run with `dotnet run --project src/TimeQuest.App`, or start `src/TimeQuest.App/bin/x64/Debug/net10.0-windows10.0.19041.0/win-x64/TimeQuest.exe`. Without a Supabase config, the app opens on a setup screen.

The app can also read its config from `%LOCALAPPDATA%\TimeQuest\appsettings.local.json`, or from the `TIMEQUEST_Supabase__Url` and `TIMEQUEST_Supabase__AnonKey` environment variables. It writes a log to `%LOCALAPPDATA%\TimeQuest\timequest.log`.

The default build is unpackaged. To build an MSIX package, add `-p:WindowsPackageType=MSIX -p:WindowsAppSDKSelfContained=false`.

ALL RIGHTS RESERVED
