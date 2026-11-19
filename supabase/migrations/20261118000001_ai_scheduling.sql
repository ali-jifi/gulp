-- AI scheduling: onboarding questionnaire, extra tracking (feedback, check-ins, sleep) and schedule proposals.
-- All new tables are owner-only: coaches never see questionnaire or health data.

create type public.effort_rating as enum ('too_easy', 'just_right', 'too_hard');
create type public.proposal_kind as enum ('initial', 'adaptive');
create type public.proposal_status as enum ('pending', 'accepted', 'rejected', 'superseded', 'failed');

-- Validated by the generate-schedule Edge Function (functions/_shared/onboarding.ts); written only by it.
create table public.onboarding_answers (
  user_id    uuid primary key references public.profiles (id) on delete cascade,
  answers    jsonb not null check (jsonb_typeof(answers) = 'object'),
  version    integer not null default 1,
  updated_at timestamptz not null default now()
);

create table public.quest_feedback (
  quest_id    uuid primary key references public.quest_instances (id) on delete cascade,
  user_id     uuid not null references public.profiles (id) on delete cascade,
  effort      public.effort_rating not null,
  energy      smallint not null check (energy between 1 and 5),
  performance smallint check (performance between 1 and 5),
  note        text check (char_length(note) <= 500),
  created_at  timestamptz not null default now()
);
create index on public.quest_feedback (user_id);

create table public.weekly_checkins (
  user_id        uuid not null references public.profiles (id) on delete cascade,
  week_start     date not null check (extract(isodow from week_start) = 1),
  fatigue        smallint not null check (fatigue between 1 and 5),
  soreness       smallint not null check (soreness between 1 and 5),
  soreness_areas text[] not null default '{}'
                 check (soreness_areas <@ array['wrists', 'hands', 'back', 'neck', 'shoulders', 'eyes', 'other']::text[]),
  satisfaction   smallint not null check (satisfaction between 1 and 5),
  created_at     timestamptz not null default now(),
  updated_at     timestamptz not null default now(),
  primary key (user_id, week_start)
);

-- local_date is the owner's local date of waking up.
create table public.sleep_logs (
  user_id    uuid not null references public.profiles (id) on delete cascade,
  local_date date not null,
  bed_at     timestamptz not null,
  wake_at    timestamptz not null,
  quality    smallint check (quality between 1 and 5),
  created_at timestamptz not null default now(),
  primary key (user_id, local_date),
  check (wake_at > bed_at and wake_at - bed_at <= interval '16 hours')
);

-- Every proposal is kept (pilot data: adherence of AI vs template schedules), including failed generations.
create table public.schedule_proposals (
  id                      uuid primary key default gen_random_uuid(),
  user_id                 uuid not null references public.profiles (id) on delete cascade,
  kind                    public.proposal_kind not null,
  status                  public.proposal_status not null default 'pending',
  week_start              date,
  input_snapshot          jsonb not null default '{}'::jsonb,
  proposed_blocks         jsonb not null default '[]'::jsonb,
  changes                 jsonb,
  accepted_change_indexes integer[],
  summary                 text not null default '',
  model                   text,
  error                   jsonb,
  created_at              timestamptz not null default now(),
  decided_at              timestamptz
);
create index on public.schedule_proposals (user_id, created_at);
create unique index schedule_proposals_one_pending on public.schedule_proposals (user_id) where status = 'pending';

alter table public.schedule_blocks
  add column source_proposal_id uuid references public.schedule_proposals (id) on delete set null;

create trigger weekly_checkins_touch before update on public.weekly_checkins
for each row execute function public.touch_updated_at();

-- RLS: owner-only. No coach policies on purpose.
alter table public.onboarding_answers enable row level security;
alter table public.quest_feedback     enable row level security;
alter table public.weekly_checkins    enable row level security;
alter table public.sleep_logs         enable row level security;
alter table public.schedule_proposals enable row level security;

create policy onboarding_answers_select_own on public.onboarding_answers for select to authenticated
  using (user_id = (select auth.uid()));

create policy schedule_proposals_select_own on public.schedule_proposals for select to authenticated
  using (user_id = (select auth.uid()));

-- Feedback only on the caller's own completed quests; performance only for Game/Mechanics/Review.
create policy quest_feedback_select_own on public.quest_feedback for select to authenticated
  using (user_id = (select auth.uid()));
create policy quest_feedback_insert_own on public.quest_feedback for insert to authenticated
  with check (
    user_id = (select auth.uid())
    and exists (
      select 1 from public.quest_instances q
      where q.id = quest_id and q.user_id = (select auth.uid()) and q.status = 'completed'
        and (performance is null or q.category in ('Game', 'Mechanics', 'Review'))
    )
  );
create policy quest_feedback_update_own on public.quest_feedback for update to authenticated
  using (user_id = (select auth.uid()))
  with check (
    user_id = (select auth.uid())
    and exists (
      select 1 from public.quest_instances q
      where q.id = quest_id and q.user_id = (select auth.uid()) and q.status = 'completed'
        and (performance is null or q.category in ('Game', 'Mechanics', 'Review'))
    )
  );

create policy weekly_checkins_own on public.weekly_checkins for all to authenticated
  using (user_id = (select auth.uid())) with check (user_id = (select auth.uid()));
create policy sleep_logs_own on public.sleep_logs for all to authenticated
  using (user_id = (select auth.uid())) with check (user_id = (select auth.uid()));

-- This project doesn't auto-grant table privileges (see 20261116000001_grants.sql).
revoke all on public.onboarding_answers, public.quest_feedback, public.weekly_checkins, public.sleep_logs,
  public.schedule_proposals from anon, authenticated;
grant all on public.onboarding_answers, public.quest_feedback, public.weekly_checkins, public.sleep_logs,
  public.schedule_proposals to service_role;
grant select on public.onboarding_answers, public.quest_feedback, public.weekly_checkins, public.sleep_logs,
  public.schedule_proposals to authenticated;
grant insert, update on public.quest_feedback to authenticated;
grant insert, update, delete on public.weekly_checkins, public.sleep_logs to authenticated;

-- Accepts or rejects a pending proposal atomically (service role only; the Edge Function validates first).
-- initial: the user's own unassigned blocks are deactivated and replaced by the proposed blocks.
-- adaptive: the chosen add/remove/modify changes are applied to own unassigned blocks only.
-- Block triggers regenerate future scheduled quests; completed/skipped/missed quests are never touched.
create function public.apply_schedule_proposal(p_user uuid, p_proposal uuid, p_accept boolean, p_change_indexes integer[])
returns jsonb
language plpgsql security definer
set search_path = ''
as $$
declare
  p public.schedule_proposals;
  b public.schedule_blocks;
  c jsonb;
  i integer;
  n integer;
  v_chosen integer[];
begin
  perform pg_advisory_xact_lock(hashtextextended(p_user::text, 0));

  select * into p from public.schedule_proposals where id = p_proposal and user_id = p_user for update;
  if not found then
    raise exception 'Proposal not found' using errcode = 'TQ404';
  end if;
  if p.status <> 'pending' then
    raise exception 'Proposal is already %', p.status using errcode = 'TQ409';
  end if;

  if not p_accept then
    update public.schedule_proposals set status = 'rejected', decided_at = now() where id = p_proposal;
    return jsonb_build_object('id', p.id, 'status', 'rejected', 'accepted_change_indexes', null);
  end if;

  if p.kind = 'initial' then
    update public.schedule_blocks set active = false
    where user_id = p_user and assigned_by is null and active;

    insert into public.schedule_blocks (user_id, title, category, weekday, start_time, duration_min, source_proposal_id)
    select p_user, x ->> 'title', (x ->> 'category')::public.block_category, (x ->> 'weekday')::smallint,
           (x ->> 'start_time')::time, (x ->> 'duration_min')::smallint, p_proposal
    from jsonb_array_elements(p.proposed_blocks) x;
  else
    n := jsonb_array_length(coalesce(p.changes, '[]'::jsonb));
    if p_change_indexes is null then
      v_chosen := array(select generate_series(0, n - 1));
    else
      v_chosen := array(select distinct unnest(p_change_indexes) order by 1);
    end if;

    foreach i in array v_chosen loop
      if i < 0 or i >= n then
        raise exception 'Change index % is out of range', i using errcode = 'TQ400';
      end if;
      c := p.changes -> i;

      if c ->> 'action' = 'add' then
        insert into public.schedule_blocks (user_id, title, category, weekday, start_time, duration_min, source_proposal_id)
        values (p_user, c -> 'after' ->> 'title', (c -> 'after' ->> 'category')::public.block_category,
                (c -> 'after' ->> 'weekday')::smallint, (c -> 'after' ->> 'start_time')::time,
                (c -> 'after' ->> 'duration_min')::smallint, p_proposal);
        continue;
      end if;

      select * into b from public.schedule_blocks
      where id = (c ->> 'block_id')::uuid and user_id = p_user for update;
      if not found or not b.active then
        raise exception 'A block in this proposal no longer exists' using errcode = 'TQ409';
      end if;
      if b.assigned_by is not null then
        raise exception 'Coach-assigned blocks cannot be changed' using errcode = 'TQ409';
      end if;
      if b.updated_at > p.created_at then
        raise exception 'Block "%" was edited after this proposal was made', b.title using errcode = 'TQ409';
      end if;

      if c ->> 'action' = 'remove' then
        update public.schedule_blocks set active = false where id = b.id;
      else
        update public.schedule_blocks
        set title = c -> 'after' ->> 'title',
            category = (c -> 'after' ->> 'category')::public.block_category,
            weekday = (c -> 'after' ->> 'weekday')::smallint,
            start_time = (c -> 'after' ->> 'start_time')::time,
            duration_min = (c -> 'after' ->> 'duration_min')::smallint,
            source_proposal_id = p_proposal
        where id = b.id;
      end if;
    end loop;
  end if;

  update public.schedule_proposals
  set status = 'accepted', decided_at = now(), accepted_change_indexes = v_chosen
  where id = p_proposal;

  return jsonb_build_object('id', p.id, 'status', 'accepted', 'accepted_change_indexes', to_jsonb(v_chosen));
end;
$$;

revoke execute on function public.apply_schedule_proposal(uuid, uuid, boolean, integer[]) from public, anon, authenticated;
grant execute on function public.apply_schedule_proposal(uuid, uuid, boolean, integer[]) to service_role;
