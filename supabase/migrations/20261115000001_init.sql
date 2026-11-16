-- TimeQuest core schema: 8 tables, enums, profile bootstrap trigger, XP views.

create type public.user_role as enum ('athlete', 'coach');
create type public.block_category as enum ('Game', 'Mechanics', 'Review', 'Physical', 'Recovery');
create type public.quest_status as enum ('scheduled', 'completed', 'skipped', 'missed');
create type public.skip_reason as enum ('sick', 'school', 'rest', 'other');
create type public.xp_kind as enum ('quest', 'balance_bonus', 'streak_bonus', 'break');

create function public.is_valid_timezone(tz text)
returns boolean
language plpgsql immutable
set search_path = ''
as $$
begin
  perform timestamptz '2000-01-01 00:00Z' at time zone tz;
  return true;
exception when others then
  return false;
end;
$$;

-- Cumulative XP to reach level n is 50*n*(n-1); invert it.
create function public.level_for_xp(xp integer)
returns integer
language sql immutable
set search_path = ''
as $$
  select greatest(1, floor((1 + sqrt(1 + 0.08 * greatest(xp, 0))) / 2))::integer;
$$;

create function public.gen_invite_code()
returns text
language sql volatile
set search_path = ''
as $$
  select string_agg(substr('ABCDEFGHJKLMNPQRSTUVWXYZ23456789', 1 + floor(random() * 32)::integer, 1), '')
  from generate_series(1, 6);
$$;

create table public.profiles (
  id                   uuid primary key references auth.users (id) on delete cascade,
  display_name         text not null check (char_length(display_name) between 1 and 40),
  role                 public.user_role not null default 'athlete',
  timezone             text not null default 'UTC' check (public.is_valid_timezone(timezone)),
  avatar_base          integer not null default 1 check (avatar_base between 1 and 6),
  break_every_min      smallint not null default 60 check (break_every_min between 30 and 120),
  break_len_min        smallint not null default 10 check (break_len_min between 1 and 30),
  daily_screen_cap_min smallint not null default 480 check (daily_screen_cap_min between 30 and 1440),
  reminder_lead_min    smallint not null default 10 check (reminder_lead_min between 0 and 60),
  created_at           timestamptz not null default now()
);

create table public.teams (
  id          uuid primary key default gen_random_uuid(),
  name        text not null check (char_length(name) between 1 and 60),
  coach_id    uuid not null unique references public.profiles (id) on delete cascade,
  invite_code text not null unique default public.gen_invite_code() check (invite_code ~ '^[A-Z0-9]{6}$'),
  created_at  timestamptz not null default now()
);

create table public.team_members (
  team_id   uuid not null references public.teams (id) on delete cascade,
  user_id   uuid not null unique references public.profiles (id) on delete cascade,
  joined_at timestamptz not null default now(),
  primary key (team_id, user_id)
);

create table public.templates (
  id                uuid primary key default gen_random_uuid(),
  name              text not null,
  description       text not null default '',
  target_hours_week numeric(4, 1) not null check (target_hours_week > 0 and target_hours_week <= 168),
  created_by        uuid references public.profiles (id) on delete cascade,
  is_seed           boolean not null default false,
  created_at        timestamptz not null default now()
);

create table public.template_blocks (
  id           uuid primary key default gen_random_uuid(),
  template_id  uuid not null references public.templates (id) on delete cascade,
  title        text not null check (char_length(title) between 1 and 80),
  category     public.block_category not null,
  weekday      smallint not null check (weekday between 1 and 7),
  start_time   time not null,
  duration_min smallint not null check (duration_min between 15 and 240),
  check (extract(epoch from start_time) / 60 + duration_min <= 1440)
);
create index on public.template_blocks (template_id);

-- weekday is ISO (1 = Monday); start_time is wall-clock time in the owner's profiles.timezone.
create table public.schedule_blocks (
  id                       uuid primary key default gen_random_uuid(),
  user_id                  uuid not null references public.profiles (id) on delete cascade,
  title                    text not null check (char_length(title) between 1 and 80),
  category                 public.block_category not null,
  weekday                  smallint not null check (weekday between 1 and 7),
  start_time               time not null,
  duration_min             smallint not null check (duration_min between 15 and 240),
  notes                    text check (char_length(notes) <= 2000),
  assigned_by              uuid references public.profiles (id) on delete set null,
  source_template_id       uuid references public.templates (id) on delete set null,
  source_template_block_id uuid references public.template_blocks (id) on delete set null,
  active                   boolean not null default true,
  check (extract(epoch from start_time) / 60 + duration_min <= 1440),
  created_at               timestamptz not null default now(),
  updated_at               timestamptz not null default now()
);
create index on public.schedule_blocks (user_id);
create index on public.schedule_blocks (source_template_block_id) where assigned_by is not null;

-- title/category are snapshotted so edits only affect future instances and history survives block deletion.
create table public.quest_instances (
  id           uuid primary key default gen_random_uuid(),
  block_id     uuid references public.schedule_blocks (id) on delete set null,
  user_id      uuid not null references public.profiles (id) on delete cascade,
  title        text not null,
  category     public.block_category not null,
  local_date   date not null,
  starts_at    timestamptz not null,
  ends_at      timestamptz not null,
  status       public.quest_status not null default 'scheduled',
  completed_at timestamptz,
  skip_reason  public.skip_reason,
  created_at   timestamptz not null default now(),
  unique (block_id, starts_at),
  check (ends_at > starts_at),
  check ((status = 'completed') = (completed_at is not null)),
  check ((status = 'skipped') = (skip_reason is not null))
);
create index on public.quest_instances (user_id, local_date);
create index on public.quest_instances (user_id, starts_at);

-- Append-only ledger. local_date is the quest's local day in the owner's timezone (drives cap, bonus, weekly XP).
create table public.xp_events (
  id         uuid primary key default gen_random_uuid(),
  user_id    uuid not null references public.profiles (id) on delete cascade,
  quest_id   uuid references public.quest_instances (id) on delete set null,
  amount     integer not null check (amount >= 0),
  kind       public.xp_kind not null,
  local_date date not null,
  created_at timestamptz not null default now()
);
create index on public.xp_events (user_id, local_date);
create unique index xp_events_one_balance_bonus_per_day on public.xp_events (user_id, local_date) where kind = 'balance_bonus';

create function public.touch_updated_at()
returns trigger
language plpgsql
set search_path = ''
as $$
begin
  new.updated_at := now();
  return new;
end;
$$;

create trigger schedule_blocks_touch before update on public.schedule_blocks
for each row execute function public.touch_updated_at();

-- Profile bootstrap from signup metadata (email signup passes role/display_name/timezone/avatar_base; Discord passes its own claims).
create function public.handle_new_user()
returns trigger
language plpgsql security definer
set search_path = ''
as $$
declare
  m jsonb := coalesce(new.raw_user_meta_data, '{}'::jsonb);
  v_tz text := coalesce(nullif(m ->> 'timezone', ''), 'UTC');
  v_name text := coalesce(
    nullif(trim(m ->> 'display_name'), ''),
    nullif(trim(m -> 'custom_claims' ->> 'global_name'), ''),
    nullif(trim(m ->> 'full_name'), ''),
    nullif(trim(m ->> 'name'), ''),
    nullif(split_part(coalesce(new.email, ''), '@', 1), ''),
    'Player');
begin
  if not public.is_valid_timezone(v_tz) then
    v_tz := 'UTC';
  end if;

  insert into public.profiles (id, display_name, role, timezone, avatar_base)
  values (
    new.id,
    left(v_name, 40),
    case when m ->> 'role' in ('athlete', 'coach') then (m ->> 'role')::public.user_role else 'athlete' end,
    v_tz,
    case when m ->> 'avatar_base' ~ '^[1-6]$' then (m ->> 'avatar_base')::integer else 1 end
  );
  return new;
end;
$$;

create trigger on_auth_user_created after insert on auth.users
for each row execute function public.handle_new_user();

-- Views run with the caller's privileges, so RLS on xp_events/quest_instances applies.
create view public.user_xp_totals with (security_invoker = true) as
select
  t.user_id,
  t.total_xp,
  l.level,
  50 * l.level * (l.level - 1) as level_xp_start,
  50 * (l.level + 1) * l.level as next_level_xp
from (
  select user_id, sum(amount)::integer as total_xp
  from public.xp_events
  group by user_id
) t
cross join lateral (select public.level_for_xp(t.total_xp) as level) l;

-- week_start is the Monday of the owner's local week.
create view public.weekly_xp with (security_invoker = true) as
select user_id, date_trunc('week', local_date)::date as week_start, sum(amount)::integer as xp
from public.xp_events
group by user_id, date_trunc('week', local_date);

create view public.quest_days with (security_invoker = true) as
select
  user_id,
  local_date,
  count(*)::integer as total,
  count(*) filter (where status = 'completed')::integer as completed,
  count(*) filter (where status = 'skipped')::integer as skipped,
  count(*) filter (where status = 'missed')::integer as missed,
  count(*) filter (where status = 'scheduled')::integer as scheduled
from public.quest_instances
group by user_id, local_date;
