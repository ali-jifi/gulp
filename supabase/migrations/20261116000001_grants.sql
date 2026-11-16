-- Newer projects don't grant table privileges to API roles by default, so grant them explicitly.
-- RLS policies still decide which rows each user can see.

grant usage on schema public to authenticated, service_role;

grant all on all tables in schema public to service_role;

grant select on all tables in schema public to authenticated;
grant update on public.profiles to authenticated;
grant insert, update, delete on public.schedule_blocks to authenticated;
grant update (name) on public.teams to authenticated;
grant delete on public.team_members to authenticated;
