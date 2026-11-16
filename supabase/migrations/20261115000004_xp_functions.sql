-- Atomic XP writes, called only by Edge Functions (service role).
-- The Edge Function computes awards with _shared/xp.ts; these functions serialize per user,
-- re-check quest state, enforce once-per-day balance bonus and clamp to the daily cap.

create function public.award_quest_completion(p_user uuid, p_quest uuid, p_events jsonb, p_daily_cap integer)
returns jsonb
language plpgsql security definer
set search_path = ''
as $$
declare
  q public.quest_instances;
  e jsonb;
  v_kind public.xp_kind;
  v_amount integer;
  v_day_xp integer;
  v_awarded jsonb := '[]'::jsonb;
begin
  perform pg_advisory_xact_lock(hashtextextended(p_user::text, 0));

  select * into q from public.quest_instances where id = p_quest and user_id = p_user for update;
  if not found then
    raise exception 'Quest not found' using errcode = 'TQ404';
  end if;
  if q.status <> 'scheduled' then
    raise exception 'Quest is already %', q.status using errcode = 'TQ409';
  end if;

  update public.quest_instances
  set status = 'completed', completed_at = now()
  where id = p_quest
  returning * into q;

  select coalesce(sum(amount), 0) into v_day_xp
  from public.xp_events where user_id = p_user and local_date = q.local_date;

  for e in select * from jsonb_array_elements(coalesce(p_events, '[]'::jsonb)) loop
    v_kind := (e ->> 'kind')::public.xp_kind;
    if v_kind = 'balance_bonus' and exists (
      select 1 from public.xp_events
      where user_id = p_user and local_date = q.local_date and kind = 'balance_bonus'
    ) then
      continue;
    end if;

    v_amount := least((e ->> 'amount')::integer, p_daily_cap - v_day_xp);
    continue when v_amount <= 0;

    insert into public.xp_events (user_id, quest_id, amount, kind, local_date)
    values (p_user, p_quest, v_amount, v_kind, q.local_date);

    v_day_xp := v_day_xp + v_amount;
    v_awarded := v_awarded || jsonb_build_object('kind', v_kind, 'amount', v_amount);
  end loop;

  return jsonb_build_object('quest', to_jsonb(q), 'xp_awarded', v_awarded, 'day_xp', v_day_xp);
end;
$$;

create function public.award_break(p_user uuid, p_quest uuid, p_amount integer, p_daily_cap integer, p_max_breaks integer)
returns jsonb
language plpgsql security definer
set search_path = ''
as $$
declare
  q public.quest_instances;
  v_amount integer;
  v_day_xp integer;
begin
  perform pg_advisory_xact_lock(hashtextextended(p_user::text, 0));

  select * into q from public.quest_instances where id = p_quest and user_id = p_user for update;
  if not found then
    raise exception 'Quest not found' using errcode = 'TQ404';
  end if;
  if q.status in ('skipped', 'missed') then
    raise exception 'Quest is %', q.status using errcode = 'TQ409';
  end if;
  if (select count(*) from public.xp_events where quest_id = p_quest and kind = 'break') >= p_max_breaks then
    raise exception 'All breaks for this quest are already acknowledged' using errcode = 'TQ409';
  end if;

  select coalesce(sum(amount), 0) into v_day_xp
  from public.xp_events where user_id = p_user and local_date = q.local_date;

  -- Always logged (possibly 0 XP once capped) so break acknowledgements stay measurable (H3).
  v_amount := greatest(0, least(p_amount, p_daily_cap - v_day_xp));
  insert into public.xp_events (user_id, quest_id, amount, kind, local_date)
  values (p_user, p_quest, v_amount, 'break', q.local_date);
  v_day_xp := v_day_xp + v_amount;

  return jsonb_build_object(
    'quest', to_jsonb(q),
    'xp_awarded', jsonb_build_array(jsonb_build_object('kind', 'break', 'amount', v_amount)),
    'day_xp', v_day_xp);
end;
$$;

revoke execute on function
  public.award_quest_completion(uuid, uuid, jsonb, integer),
  public.award_break(uuid, uuid, integer, integer, integer),
  public.handle_new_user(),
  public.gen_invite_code()
from public, anon, authenticated;
grant execute on function
  public.award_quest_completion(uuid, uuid, jsonb, integer),
  public.award_break(uuid, uuid, integer, integer, integer),
  public.gen_invite_code()
to service_role;
