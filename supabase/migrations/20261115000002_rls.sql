-- Row Level Security. Edge Functions use the service role and bypass RLS;
-- the desktop client (authenticated role) only gets what is granted here.

alter table public.profiles        enable row level security;
alter table public.teams           enable row level security;
alter table public.team_members    enable row level security;
alter table public.templates       enable row level security;
alter table public.template_blocks enable row level security;
alter table public.schedule_blocks enable row level security;
alter table public.quest_instances enable row level security;
alter table public.xp_events       enable row level security;

revoke all on all tables in schema public from anon;

-- Writes that award XP, cross users or must be trusted go through Edge Functions only.
revoke insert, update, delete on public.quest_instances, public.xp_events, public.team_members from authenticated;
revoke insert, delete on public.teams from authenticated;
revoke insert, update, delete on public.templates, public.template_blocks from authenticated;
revoke insert, delete on public.profiles from authenticated;

-- Helpers are security definer so policies can consult other tables without RLS recursion.
create function public.my_team_id()
returns uuid
language sql stable security definer
set search_path = ''
as $$
  select team_id from public.team_members where user_id = auth.uid()
  union all
  select id from public.teams where coach_id = auth.uid()
  limit 1;
$$;

create function public.is_coach_of(p_user uuid)
returns boolean
language sql stable security definer
set search_path = ''
as $$
  select exists (
    select 1
    from public.team_members m
    join public.teams t on t.id = m.team_id
    where m.user_id = p_user and t.coach_id = auth.uid()
  );
$$;

revoke execute on function public.my_team_id(), public.is_coach_of(uuid) from public, anon;
grant execute on function public.my_team_id(), public.is_coach_of(uuid) to authenticated, service_role;

-- profiles: own row only (teammates are exposed through team_directory).
create policy profiles_select_own on public.profiles for select to authenticated
  using (id = (select auth.uid()));
create policy profiles_update_own on public.profiles for update to authenticated
  using (id = (select auth.uid())) with check (id = (select auth.uid()));

-- teams: visible to their coach and members; coach may rename.
create policy teams_select on public.teams for select to authenticated
  using (coach_id = (select auth.uid()) or id = (select public.my_team_id()));
create policy teams_update_coach on public.teams for update to authenticated
  using (coach_id = (select auth.uid())) with check (coach_id = (select auth.uid()));
revoke update on public.teams from authenticated;
grant update (name) on public.teams to authenticated;

-- team_members: members and coach see the roster; a member may leave, the coach may remove.
create policy team_members_select on public.team_members for select to authenticated
  using (team_id = (select public.my_team_id()));
create policy team_members_delete on public.team_members for delete to authenticated
  using (
    user_id = (select auth.uid())
    or exists (select 1 from public.teams t where t.id = team_id and t.coach_id = (select auth.uid()))
  );
grant delete on public.team_members to authenticated;

-- templates: read-only catalog.
create policy templates_select on public.templates for select to authenticated
  using (is_seed or created_by = (select auth.uid()));
create policy template_blocks_select on public.template_blocks for select to authenticated
  using (exists (
    select 1 from public.templates t
    where t.id = template_id and (t.is_seed or t.created_by = (select auth.uid()))
  ));

-- schedule_blocks: owner reads all own blocks; owner writes only unassigned (unlocked) blocks.
-- Coaches read team blocks through coach_team_blocks (notes hidden on unassigned blocks).
create policy schedule_blocks_select_own on public.schedule_blocks for select to authenticated
  using (user_id = (select auth.uid()));
create policy schedule_blocks_insert_own on public.schedule_blocks for insert to authenticated
  with check (user_id = (select auth.uid()) and assigned_by is null);
create policy schedule_blocks_update_own on public.schedule_blocks for update to authenticated
  using (user_id = (select auth.uid()) and assigned_by is null)
  with check (user_id = (select auth.uid()) and assigned_by is null);
create policy schedule_blocks_delete_own on public.schedule_blocks for delete to authenticated
  using (user_id = (select auth.uid()) and assigned_by is null);

-- quest_instances: owner and the owner's coach can read; writes via Edge Functions / generator only.
create policy quest_instances_select on public.quest_instances for select to authenticated
  using (user_id = (select auth.uid()) or public.is_coach_of(user_id));

-- xp_events: owner reads; only the service role writes (no insert policy, no grant).
create policy xp_events_select_own on public.xp_events for select to authenticated
  using (user_id = (select auth.uid()));

-- Security-definer views (owned by postgres, so they bypass RLS and filter explicitly).

create view public.coach_team_blocks as
select
  b.id, b.user_id, b.title, b.category, b.weekday, b.start_time, b.duration_min,
  case when b.assigned_by is not null then b.notes end as notes,
  b.assigned_by, b.source_template_id, b.source_template_block_id, b.active, b.created_at, b.updated_at
from public.schedule_blocks b
where public.is_coach_of(b.user_id);

create view public.team_directory as
select t.id as team_id, p.id as user_id, p.display_name, p.avatar_base, p.role, true as is_coach
from public.teams t
join public.profiles p on p.id = t.coach_id
where t.id = public.my_team_id()
union all
select m.team_id, p.id, p.display_name, p.avatar_base, p.role, false
from public.team_members m
join public.profiles p on p.id = m.user_id
where m.team_id = public.my_team_id();

revoke all on public.coach_team_blocks, public.team_directory from anon, authenticated;
grant select on public.coach_team_blocks, public.team_directory to authenticated;

-- Realtime: client subscribes to its own schedule_blocks and quest_instances (RLS filtered).
alter table public.schedule_blocks replica identity full;
alter table public.quest_instances replica identity full;
alter publication supabase_realtime add table public.schedule_blocks, public.quest_instances;
