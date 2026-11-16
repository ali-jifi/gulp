-- Quest instance generation (FR-3), kept 14 days ahead, plus triggers so block edits only touch future instances.

create function public.generate_quest_instances(p_user uuid default null)
returns integer
language plpgsql security definer
set search_path = ''
as $$
declare
  v_inserted integer;
begin
  update public.quest_instances
  set status = 'missed'
  where status = 'scheduled'
    and ends_at + interval '6 hours' < now()
    and (p_user is null or user_id = p_user);

  delete from public.quest_instances q
  using public.schedule_blocks b
  where q.block_id = b.id
    and not b.active
    and q.status = 'scheduled'
    and q.starts_at > now()
    and (p_user is null or q.user_id = p_user);

  -- date + time gives a local wall-clock timestamp; AT TIME ZONE converts it to UTC (DST-aware).
  insert into public.quest_instances (block_id, user_id, title, category, local_date, starts_at, ends_at)
  select b.id, b.user_id, b.title, b.category, d.day, s.starts_at, s.starts_at + make_interval(mins => b.duration_min)
  from public.schedule_blocks b
  join public.profiles p on p.id = b.user_id
  cross join lateral (
    select g::date as day
    from generate_series((now() at time zone p.timezone)::date, (now() at time zone p.timezone)::date + 13, interval '1 day') g
  ) d
  cross join lateral (select (d.day + b.start_time) at time zone p.timezone as starts_at) s
  where b.active
    and extract(isodow from d.day) = b.weekday
    and s.starts_at > now()
    and (p_user is null or b.user_id = p_user)
    -- one instance per block per day, even if the block moved after its instance was skipped
    and not exists (select 1 from public.quest_instances x where x.block_id = b.id and x.local_date = d.day)
  on conflict (block_id, starts_at) do nothing;

  get diagnostics v_inserted = row_count;
  return v_inserted;
end;
$$;

create function public.sync_block_instances()
returns trigger
language plpgsql security definer
set search_path = ''
as $$
begin
  if tg_op = 'DELETE' then
    delete from public.quest_instances
    where block_id = old.id and status = 'scheduled' and starts_at > now();
    return old;
  end if;

  if tg_op = 'UPDATE' then
    if (new.title, new.category, new.weekday, new.start_time, new.duration_min, new.active, new.user_id)
       is not distinct from (old.title, old.category, old.weekday, old.start_time, old.duration_min, old.active, old.user_id) then
      return new;
    end if;
    delete from public.quest_instances
    where block_id = new.id and status = 'scheduled' and starts_at > now();
  end if;

  perform public.generate_quest_instances(new.user_id);
  return new;
end;
$$;

-- BEFORE DELETE so instances are cleaned up while block_id is still set (FK then nulls the rest).
create trigger schedule_blocks_sync_delete before delete on public.schedule_blocks
for each row execute function public.sync_block_instances();
create trigger schedule_blocks_sync after insert or update on public.schedule_blocks
for each row execute function public.sync_block_instances();

create function public.sync_profile_timezone()
returns trigger
language plpgsql security definer
set search_path = ''
as $$
begin
  delete from public.quest_instances
  where user_id = new.id and status = 'scheduled' and starts_at > now();
  perform public.generate_quest_instances(new.id);
  return new;
end;
$$;

create trigger profiles_timezone_sync after update of timezone on public.profiles
for each row when (old.timezone is distinct from new.timezone)
execute function public.sync_profile_timezone();

revoke execute on function public.generate_quest_instances(uuid), public.sync_block_instances(), public.sync_profile_timezone()
  from public, anon, authenticated;
grant execute on function public.generate_quest_instances(uuid) to service_role;

create extension if not exists pg_cron with schema pg_catalog;

select cron.schedule('generate-quest-instances', '0 3 * * *', 'select public.generate_quest_instances()');
