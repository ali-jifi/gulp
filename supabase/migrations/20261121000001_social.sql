-- Team, competition and cosmetics update (see .claude/social-contract.md).
-- All writes to the new tables go through Edge Functions (service role); clients only read under RLS.

create type public.team_role as enum ('member', 'captain', 'assistant');
create type public.team_goal_kind as enum ('team_xp', 'avg_completion');
create type public.h2h_metric as enum ('xp', 'physical_minutes', 'completion');
create type public.h2h_status as enum ('pending', 'active', 'declined', 'cancelled', 'expired', 'completed');
create type public.team_challenge_kind as enum
  ('break_acks', 'balance_days', 'physical_minutes', 'completion', 'perfect_days', 'streak');
create type public.coin_kind as enum
  ('challenge_win', 'challenge_tie', 'team_goal', 'team_challenge', 'achievement', 'season', 'purchase');
create type public.cosmetic_slot as enum ('frame', 'banner', 'badge', 'title');
create type public.cosmetic_source as enum ('level', 'achievement', 'shop', 'season', 'default');
create type public.season_tier as enum ('bronze', 'silver', 'gold', 'platinum', 'diamond');

-- Team roles (the owner is teams.coach_id and has no team_members row).
alter table public.team_members add column team_role public.team_role not null default 'member';
create unique index team_members_one_captain on public.team_members (team_id) where team_role = 'captain';

-- One goal per team per week (week_start = the owner's local Monday).
create table public.team_goals (
  team_id     uuid not null references public.teams (id) on delete cascade,
  week_start  date not null check (extract(isodow from week_start) = 1),
  kind        public.team_goal_kind not null,
  target      integer not null,
  set_by      uuid references public.profiles (id) on delete set null,
  achieved_at timestamptz,
  settled_at  timestamptz,
  created_at  timestamptz not null default now(),
  updated_at  timestamptz not null default now(),
  primary key (team_id, week_start),
  check ((kind = 'team_xp' and target between 100 and 100000)
      or (kind = 'avg_completion' and target between 10 and 100))
);
create trigger team_goals_touch before update on public.team_goals
for each row execute function public.touch_updated_at();

create table public.announcements (
  id         uuid primary key default gen_random_uuid(),
  team_id    uuid not null references public.teams (id) on delete cascade,
  author_id  uuid not null references public.profiles (id) on delete cascade,
  body       text not null check (char_length(body) between 1 and 280),
  created_at timestamptz not null default now()
);
create index on public.announcements (team_id, created_at desc);

create table public.h2h_challenges (
  id               uuid primary key default gen_random_uuid(),
  team_id          uuid not null references public.teams (id) on delete cascade,
  week_start       date not null check (extract(isodow from week_start) = 1),
  challenger_id    uuid not null references public.profiles (id) on delete cascade,
  opponent_id      uuid not null references public.profiles (id) on delete cascade,
  metric           public.h2h_metric not null,
  status           public.h2h_status not null default 'pending',
  challenger_score integer,
  opponent_score   integer,
  winner_id        uuid references public.profiles (id) on delete set null,
  created_at       timestamptz not null default now(),
  responded_at     timestamptz,
  settled_at       timestamptz,
  check (challenger_id <> opponent_id)
);
create index on public.h2h_challenges (team_id, week_start);
create index on public.h2h_challenges (challenger_id, week_start);
create index on public.h2h_challenges (opponent_id, week_start);
-- At most one open challenge per unordered pair per week.
create unique index h2h_challenges_one_open_per_pair on public.h2h_challenges
  (week_start, least(challenger_id, opponent_id), greatest(challenger_id, opponent_id))
  where status in ('pending', 'active');

-- set_by null = auto-picked.
create table public.team_challenges (
  team_id    uuid not null references public.teams (id) on delete cascade,
  week_start date not null check (extract(isodow from week_start) = 1),
  kind       public.team_challenge_kind not null,
  set_by     uuid references public.profiles (id) on delete set null,
  winner_ids uuid[] not null default '{}',
  settled_at timestamptz,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  primary key (team_id, week_start)
);
create trigger team_challenges_touch before update on public.team_challenges
for each row execute function public.touch_updated_at();

-- Final top 3 of a team's weekly XP board, stored once the week has ended (drives podium achievements).
create table public.team_podiums (
  team_id    uuid not null references public.teams (id) on delete cascade,
  week_start date not null check (extract(isodow from week_start) = 1),
  user_id    uuid not null references public.profiles (id) on delete cascade,
  rank       smallint not null check (rank between 1 and 3),
  score      integer not null,
  primary key (team_id, week_start, user_id)
);
create index on public.team_podiums (user_id);

-- Catalogs. reward_item_id gets its FK after both catalogs are seeded (the two tables reference each other).
create table public.achievements (
  id             text primary key check (id ~ '^[a-z0-9_]+$'),
  name           text not null,
  description    text not null,
  target         integer not null check (target > 0),
  coins          integer not null check (coins >= 0),
  reward_item_id text not null,
  sort           smallint not null default 0
);

create table public.cosmetic_items (
  id             text primary key check (id ~ '^[a-z0-9_]+$'),
  slot           public.cosmetic_slot not null,
  name           text not null,
  description    text not null default '',
  source         public.cosmetic_source not null,
  art            jsonb not null,
  unlock_level   integer check (unlock_level between 2 and 100),
  price          integer check (price > 0),
  achievement_id text references public.achievements (id),
  sort           smallint not null default 0,
  check ((source = 'level') = (unlock_level is not null)),
  check ((source = 'shop') = (price is not null)),
  check ((source = 'achievement') = (achievement_id is not null)),
  check (jsonb_typeof(art -> 'colors') = 'array' and jsonb_array_length(art -> 'colors') >= 1),
  check (not jsonb_path_exists(art, '$.colors[*] ? (!(@ like_regex "^#[0-9A-Fa-f]{6}$"))')),
  check (coalesce(case slot
    when 'frame' then art ->> 'style' in ('ring', 'double_ring', 'dashed', 'laurel', 'gem', 'flame', 'pixel', 'season')
    when 'banner' then art ->> 'style' in ('pennant', 'ribbon', 'flag', 'chevron', 'split', 'stripes')
    when 'badge' then art ->> 'style' in ('star', 'shield', 'bolt', 'crown', 'medal', 'diamond', 'heart', 'trophy')
    else art ->> 'style' in ('plain', 'gold', 'glow') and char_length(art ->> 'text') between 1 and 24
  end, false))
);

create table public.user_cosmetics (
  user_id     uuid not null references public.profiles (id) on delete cascade,
  item_id     text not null references public.cosmetic_items (id) on delete cascade,
  acquired_at timestamptz not null default now(),
  primary key (user_id, item_id)
);

create table public.user_achievements (
  user_id        uuid not null references public.profiles (id) on delete cascade,
  achievement_id text not null references public.achievements (id) on delete cascade,
  earned_at      timestamptz not null default now(),
  primary key (user_id, achievement_id)
);

-- season_id is the calendar month in the player's time zone.
create table public.season_results (
  user_id         uuid not null references public.profiles (id) on delete cascade,
  season_id       text not null check (season_id ~ '^\d{4}-(0[1-9]|1[0-2])$'),
  tier            public.season_tier not null,
  qualifying_days integer not null check (qualifying_days >= 0),
  created_at      timestamptz not null default now(),
  primary key (user_id, season_id)
);

-- Coin ledger. Balance = floor(total_xp / 10) + sum(amount). unique (user_id, kind, ref) makes grants idempotent.
-- note + notified_at drive the "notices" shown once to the player.
create table public.coin_events (
  id          uuid primary key default gen_random_uuid(),
  user_id     uuid not null references public.profiles (id) on delete cascade,
  kind        public.coin_kind not null,
  ref         text not null,
  amount      integer not null,
  note        text not null default '',
  notified_at timestamptz,
  created_at  timestamptz not null default now(),
  unique (user_id, kind, ref),
  check (case when kind = 'purchase' then amount < 0 else amount >= 0 end)
);
create index coin_events_unnotified on public.coin_events (user_id) where notified_at is null;

alter table public.profiles
  add column equipped_frame  text references public.cosmetic_items (id) on delete set null,
  add column equipped_banner text references public.cosmetic_items (id) on delete set null,
  add column equipped_badge  text references public.cosmetic_items (id) on delete set null,
  add column equipped_title  text references public.cosmetic_items (id) on delete set null;

-- Seeds -------------------------------------------------------------------------------------------

insert into public.achievements (id, name, description, target, coins, reward_item_id, sort) values
  ('first_quest',        'First quest',        'Complete your first quest',                     1,    10, 'banner_starter',     1),
  ('quests_50',          'Dedicated',          'Complete 50 quests',                            50,   25, 'badge_medal',        2),
  ('quests_200',         'Relentless',         'Complete 200 quests',                           200,  60, 'frame_pixel',        3),
  ('streak_7',           'On a roll',          'Reach a 7-day streak',                          7,    30, 'badge_bolt',         4),
  ('streak_30',          'Unstoppable',        'Reach a 30-day streak',                         30,  100, 'frame_flame',        5),
  ('balance_10',         'Well balanced',      'Earn the balance bonus on 10 days',             10,   30, 'banner_split',       6),
  ('physical_20h',       'Iron body',          'Complete 20 hours of Physical quests',          1200, 60, 'badge_heart',        7),
  ('break_master',       'Break master',       'Acknowledge 100 health breaks',                 100,  40, 'title_break_master', 8),
  ('h2h_win_1',          'First blood',        'Win a head-to-head challenge',                  1,    20, 'title_duelist',      9),
  ('h2h_win_5',          'Rival slayer',       'Win 5 head-to-head challenges',                 5,    50, 'frame_dashed',       10),
  ('podium_any',         'On the podium',      'Finish a week in your team''s top 3',           1,    30, 'badge_trophy',       11),
  ('podium_first_3',     'Triple crown',       'Finish first on your team 3 times',             3,    75, 'title_champion',     12),
  ('team_goal_1',        'Team player',        'Be on a team that reaches its weekly goal',     1,    25, 'banner_stripes',     13),
  ('team_challenge_win', 'Challenge champion', 'Win a weekly team challenge',                   1,    30, 'title_mvp',          14),
  ('season_gold',        'Golden season',      'Finish a season at Gold or better',             1,    50, 'badge_crown',        15);

insert into public.cosmetic_items (id, slot, name, description, source, art, unlock_level, price, achievement_id, sort) values
  -- default
  ('title_rookie',       'title',  'Rookie',          'Everyone starts somewhere.',             'default', '{"style":"plain","colors":["#6B7B8C"],"text":"Rookie"}', null, null, null, 0),
  -- level
  ('frame_level2',       'frame',  'Bronze Ring',     'Reach level 2.',                         'level', '{"style":"ring","colors":["#CD7F32","#8B5A2B"]}', 2, null, null, 2),
  ('title_apprentice',   'title',  'Apprentice',      'Reach level 3.',                         'level', '{"style":"plain","colors":["#4A6FA5"],"text":"Apprentice"}', 3, null, null, 3),
  ('banner_level4',      'banner', 'Pennant',         'Reach level 4.',                         'level', '{"style":"pennant","colors":["#3A6EA5","#C9D6E8"]}', 4, null, null, 4),
  ('title_grinder',      'title',  'Grinder',         'Reach level 5.',                         'level', '{"style":"gold","colors":["#C9A227"],"text":"Grinder"}', 5, null, null, 5),
  ('badge_level6',       'badge',  'Rising Star',     'Reach level 6.',                         'level', '{"style":"star","colors":["#F2C14E","#B8860B"]}', 6, null, null, 6),
  ('frame_laurel',       'frame',  'Laurel',          'Reach level 7.',                         'level', '{"style":"laurel","colors":["#C9A227","#8A6D12"]}', 7, null, null, 7),
  ('title_tactician',    'title',  'Tactician',       'Reach level 8.',                         'level', '{"style":"plain","colors":["#2E8B57"],"text":"Tactician"}', 8, null, null, 8),
  ('banner_chevron',     'banner', 'Chevron',         'Reach level 9.',                         'level', '{"style":"chevron","colors":["#2E8B57","#A8E6CF"]}', 9, null, null, 9),
  ('title_veteran',      'title',  'Veteran',         'Reach level 10.',                        'level', '{"style":"gold","colors":["#B8860B"],"text":"Veteran"}', 10, null, null, 10),
  ('badge_shield',       'badge',  'Guardian',        'Reach level 11.',                        'level', '{"style":"shield","colors":["#4A6FA5","#DDE6F2"]}', 11, null, null, 11),
  ('title_elite',        'title',  'Elite',           'Reach level 12.',                        'level', '{"style":"glow","colors":["#7C4DFF"],"text":"Elite"}', 12, null, null, 12),
  ('frame_double',       'frame',  'Double Ring',     'Reach level 13.',                        'level', '{"style":"double_ring","colors":["#9AA5B1","#3E4C59"]}', 13, null, null, 13),
  ('banner_ribbon',      'banner', 'Victory Ribbon',  'Reach level 14.',                        'level', '{"style":"ribbon","colors":["#B22234","#F4E4C1"]}', 14, null, null, 14),
  ('title_legend',       'title',  'Legend',          'Reach level 15.',                        'level', '{"style":"glow","colors":["#FFB300"],"text":"Legend"}', 15, null, null, 15),
  -- achievement rewards
  ('banner_starter',     'banner', 'Starter Flag',    'Achievement: First quest.',              'achievement', '{"style":"flag","colors":["#3FA34D","#E8F5E9"]}', null, null, 'first_quest', 101),
  ('badge_medal',        'badge',  'Quest Medal',     'Achievement: Dedicated.',                'achievement', '{"style":"medal","colors":["#C0C0C0","#1E88E5"]}', null, null, 'quests_50', 102),
  ('frame_pixel',        'frame',  'Pixel Frame',     'Achievement: Relentless.',               'achievement', '{"style":"pixel","colors":["#00C853","#1B5E20"]}', null, null, 'quests_200', 103),
  ('badge_bolt',         'badge',  'Bolt',            'Achievement: On a roll.',                'achievement', '{"style":"bolt","colors":["#FFD600","#F57F17"]}', null, null, 'streak_7', 104),
  ('frame_flame',        'frame',  'Flame Frame',     'Achievement: Unstoppable.',              'achievement', '{"style":"flame","colors":["#FF6D00","#D50000"]}', null, null, 'streak_30', 105),
  ('banner_split',       'banner', 'Balance Banner',  'Achievement: Well balanced.',            'achievement', '{"style":"split","colors":["#1E88E5","#43A047"]}', null, null, 'balance_10', 106),
  ('badge_heart',        'badge',  'Iron Heart',      'Achievement: Iron body.',                'achievement', '{"style":"heart","colors":["#E53935","#8E0000"]}', null, null, 'physical_20h', 107),
  ('title_break_master', 'title',  'Break Master',    'Achievement: Break master.',             'achievement', '{"style":"glow","colors":["#26C6DA"],"text":"Break Master"}', null, null, 'break_master', 108),
  ('title_duelist',      'title',  'Duelist',         'Achievement: First blood.',              'achievement', '{"style":"plain","colors":["#C62828"],"text":"Duelist"}', null, null, 'h2h_win_1', 109),
  ('frame_dashed',       'frame',  'Rival Frame',     'Achievement: Rival slayer.',             'achievement', '{"style":"dashed","colors":["#D81B60","#4A148C"]}', null, null, 'h2h_win_5', 110),
  ('badge_trophy',       'badge',  'Podium Trophy',   'Achievement: On the podium.',            'achievement', '{"style":"trophy","colors":["#FFC107","#8D6E63"]}', null, null, 'podium_any', 111),
  ('title_champion',     'title',  'Champion',        'Achievement: Triple crown.',             'achievement', '{"style":"gold","colors":["#FFD700"],"text":"Champion"}', null, null, 'podium_first_3', 112),
  ('banner_stripes',     'banner', 'Team Stripes',    'Achievement: Team player.',              'achievement', '{"style":"stripes","colors":["#3949AB","#FFFFFF","#3949AB"]}', null, null, 'team_goal_1', 113),
  ('title_mvp',          'title',  'MVP',             'Achievement: Challenge champion.',       'achievement', '{"style":"glow","colors":["#FFAB00"],"text":"MVP"}', null, null, 'team_challenge_win', 114),
  ('badge_crown',        'badge',  'Gold Crown',      'Achievement: Golden season.',            'achievement', '{"style":"crown","colors":["#FFD700","#B8860B"]}', null, null, 'season_gold', 115),
  -- shop
  ('badge_lucky',        'badge',  'Lucky Star',      'Shop item.',                             'shop', '{"style":"star","colors":["#00BFA5","#004D40"]}', null, 50, null, 201),
  ('title_tryhard',      'title',  'Tryhard',         'Shop item.',                             'shop', '{"style":"plain","colors":["#FF7043"],"text":"Tryhard"}', null, 60, null, 202),
  ('banner_crimson',     'banner', 'Crimson Flag',    'Shop item.',                             'shop', '{"style":"flag","colors":["#B71C1C","#FFCDD2"]}', null, 80, null, 203),
  ('badge_thunder',      'badge',  'Thunder',         'Shop item.',                             'shop', '{"style":"bolt","colors":["#7C4DFF","#E1BEE7"]}', null, 100, null, 204),
  ('frame_neon',         'frame',  'Neon Ring',       'Shop item.',                             'shop', '{"style":"ring","colors":["#00E5FF","#7C4DFF"]}', null, 120, null, 205),
  ('frame_ice',          'frame',  'Frostbite',       'Shop item.',                             'shop', '{"style":"double_ring","colors":["#B3E5FC","#0277BD"]}', null, 150, null, 206),
  ('banner_tiger',       'banner', 'Tiger Stripes',   'Shop item.',                             'shop', '{"style":"stripes","colors":["#FF8F00","#212121","#FF8F00"]}', null, 150, null, 207),
  ('frame_retro',        'frame',  'Retro',           'Shop item.',                             'shop', '{"style":"pixel","colors":["#FF4081","#3F51B5"]}', null, 200, null, 208),
  ('banner_royal',       'banner', 'Royal Ribbon',    'Shop item.',                             'shop', '{"style":"ribbon","colors":["#4A148C","#FFD700"]}', null, 250, null, 209),
  ('frame_inferno',      'frame',  'Inferno',         'Shop item.',                             'shop', '{"style":"flame","colors":["#FFEA00","#FF3D00"]}', null, 300, null, 210),
  ('title_clutch',       'title',  'Clutch',          'Shop item.',                             'shop', '{"style":"glow","colors":["#00E676"],"text":"Clutch"}', null, 350, null, 211),
  ('frame_amethyst',     'frame',  'Amethyst',        'Shop item.',                             'shop', '{"style":"gem","colors":["#9C27B0","#4A148C"]}', null, 400, null, 212),
  -- season frames
  ('season_bronze',      'frame',  'Bronze Season',   'Finish a season at Bronze.',             'season', '{"style":"season","colors":["#CD7F32","#7A4A1E"]}', null, null, null, 301),
  ('season_silver',      'frame',  'Silver Season',   'Finish a season at Silver.',             'season', '{"style":"season","colors":["#C0C0C0","#6E7B85"]}', null, null, null, 302),
  ('season_gold',        'frame',  'Gold Season',     'Finish a season at Gold.',               'season', '{"style":"season","colors":["#FFD700","#B8860B"]}', null, null, null, 303),
  ('season_platinum',    'frame',  'Platinum Season', 'Finish a season at Platinum.',           'season', '{"style":"season","colors":["#E5E4E2","#7FB3C8"]}', null, null, null, 304),
  ('season_diamond',     'frame',  'Diamond Season',  'Finish a season at Diamond.',            'season', '{"style":"season","colors":["#B9F2FF","#3FA9F5"]}', null, null, null, 305);

alter table public.achievements
  add constraint achievements_reward_item_fk foreign key (reward_item_id) references public.cosmetic_items (id);

-- Functions (service role only) -------------------------------------------------------------------

-- Grants items (idempotent) and auto-equips the first newly granted item (catalog order) into each empty slot.
create function public.grant_items(p_user uuid, p_items text[])
returns text[]
language plpgsql security definer
set search_path = ''
as $$
declare
  v_new text[];
begin
  with ins as (
    insert into public.user_cosmetics (user_id, item_id)
    select distinct p_user, i from unnest(p_items) i
    on conflict do nothing
    returning item_id
  )
  select coalesce(array_agg(item_id), '{}') into v_new from ins;

  if cardinality(v_new) > 0 then
    update public.profiles p set
      equipped_frame  = coalesce(p.equipped_frame, f.frame),
      equipped_banner = coalesce(p.equipped_banner, f.banner),
      equipped_badge  = coalesce(p.equipped_badge, f.badge),
      equipped_title  = coalesce(p.equipped_title, f.title)
    from (
      select
        (array_agg(c.id order by c.sort, c.id) filter (where c.slot = 'frame'))[1]  as frame,
        (array_agg(c.id order by c.sort, c.id) filter (where c.slot = 'banner'))[1] as banner,
        (array_agg(c.id order by c.sort, c.id) filter (where c.slot = 'badge'))[1]  as badge,
        (array_agg(c.id order by c.sort, c.id) filter (where c.slot = 'title'))[1]  as title
      from public.cosmetic_items c
      where c.id = any (v_new)
    ) f
    where p.id = p_user;
  end if;

  return v_new;
end;
$$;

-- Grants default items and level items up to each user's current level.
create function public.sync_level_items(p_users uuid[])
returns void
language plpgsql security definer
set search_path = ''
as $$
declare
  u uuid;
  v_level integer;
begin
  foreach u in array p_users loop
    select public.level_for_xp(coalesce(sum(amount), 0)::integer) into v_level from public.xp_events where user_id = u;
    perform public.grant_items(u, array(
      select c.id from public.cosmetic_items c
      where c.source = 'default' or (c.source = 'level' and c.unlock_level <= v_level)
    ));
  end loop;
end;
$$;

create function public.coin_balance(p_user uuid)
returns integer
language sql stable security definer
set search_path = ''
as $$
  select ((select coalesce(sum(amount), 0) from public.xp_events where user_id = p_user) / 10
        + (select coalesce(sum(amount), 0) from public.coin_events where user_id = p_user))::integer;
$$;

-- All-time counters for coins and achievement progress (streak comes from _shared/stats.ts).
create function public.player_counters(p_user uuid)
returns jsonb
language sql stable security definer
set search_path = ''
as $$
  select jsonb_build_object(
    'total_xp', (select coalesce(sum(amount), 0) from public.xp_events where user_id = p_user),
    'coin_sum', (select coalesce(sum(amount), 0) from public.coin_events where user_id = p_user),
    'completed_quests', (select count(*) from public.quest_instances where user_id = p_user and status = 'completed'),
    'physical_minutes', (select coalesce(sum(extract(epoch from ends_at - starts_at)) / 60, 0)::integer
                         from public.quest_instances
                         where user_id = p_user and status = 'completed' and category = 'Physical'),
    'balance_days', (select count(*) from public.xp_events where user_id = p_user and kind = 'balance_bonus'),
    'break_acks', (select count(*) from public.xp_events where user_id = p_user and kind = 'break'),
    'h2h_wins', (select count(*) from public.coin_events where user_id = p_user and kind = 'challenge_win'),
    'team_goals', (select count(*) from public.coin_events where user_id = p_user and kind = 'team_goal'),
    'team_challenge_wins', (select count(*) from public.coin_events where user_id = p_user and kind = 'team_challenge'),
    'podiums', (select count(*) from public.team_podiums where user_id = p_user),
    'podium_firsts', (select count(*) from public.team_podiums where user_id = p_user and rank = 1),
    'gold_seasons', (select count(*) from public.season_results where user_id = p_user and tier >= 'gold')
  );
$$;

-- Purchase under the same per-user lock as XP awards, so the balance can't go negative.
create function public.buy_item(p_user uuid, p_item text)
returns integer
language plpgsql security definer
set search_path = ''
as $$
declare
  c public.cosmetic_items;
  v_balance integer;
begin
  perform pg_advisory_xact_lock(hashtextextended(p_user::text, 0));

  select * into c from public.cosmetic_items where id = p_item;
  if not found then
    raise exception 'Item not found' using errcode = 'TQ404';
  end if;
  if exists (select 1 from public.user_cosmetics where user_id = p_user and item_id = p_item) then
    raise exception 'You already own this item' using errcode = 'TQ409';
  end if;
  if c.source <> 'shop' then
    raise exception 'This item is not sold in the shop' using errcode = 'TQ409';
  end if;

  v_balance := public.coin_balance(p_user);
  if v_balance < c.price then
    raise exception 'Not enough coins' using errcode = 'TQ402';
  end if;

  insert into public.coin_events (user_id, kind, ref, amount, note, notified_at)
  values (p_user, 'purchase', p_item, -c.price, 'Bought ' || c.name, now());
  perform public.grant_items(p_user, array[p_item]);
  return v_balance - c.price;
end;
$$;

-- Leaving/removal deactivates the user's coach-assigned blocks (a user is on at most one team, so every
-- assigned block is from it); the block trigger then drops their future scheduled quests.
create function public.unassign_team_blocks()
returns trigger
language plpgsql security definer
set search_path = ''
as $$
begin
  update public.schedule_blocks set active = false
  where user_id = old.user_id and assigned_by is not null and active;
  return old;
end;
$$;

create trigger team_members_unassign after delete on public.team_members
for each row execute function public.unassign_team_blocks();

revoke execute on function
  public.grant_items(uuid, text[]),
  public.sync_level_items(uuid[]),
  public.coin_balance(uuid),
  public.player_counters(uuid),
  public.buy_item(uuid, text),
  public.unassign_team_blocks()
from public, anon, authenticated;
grant execute on function
  public.grant_items(uuid, text[]),
  public.sync_level_items(uuid[]),
  public.coin_balance(uuid),
  public.player_counters(uuid),
  public.buy_item(uuid, text)
to service_role;

-- Existing users keep their level cosmetics (old level 2/4/6 frame/banner/badge) and get the default title.
select public.sync_level_items(array(select id from public.profiles));

-- RLS --------------------------------------------------------------------------------------------

alter table public.team_goals        enable row level security;
alter table public.announcements     enable row level security;
alter table public.h2h_challenges    enable row level security;
alter table public.team_challenges   enable row level security;
alter table public.team_podiums      enable row level security;
alter table public.achievements      enable row level security;
alter table public.cosmetic_items    enable row level security;
alter table public.user_cosmetics    enable row level security;
alter table public.user_achievements enable row level security;
alter table public.season_results    enable row level security;
alter table public.coin_events       enable row level security;

-- my_team_id() covers both members and the owner.
create policy team_goals_select on public.team_goals for select to authenticated
  using (team_id = (select public.my_team_id()));
create policy announcements_select on public.announcements for select to authenticated
  using (team_id = (select public.my_team_id()));
create policy h2h_challenges_select on public.h2h_challenges for select to authenticated
  using (team_id = (select public.my_team_id()));
create policy team_challenges_select on public.team_challenges for select to authenticated
  using (team_id = (select public.my_team_id()));
create policy team_podiums_select on public.team_podiums for select to authenticated
  using (team_id = (select public.my_team_id()));

create policy achievements_select on public.achievements for select to authenticated using (true);
create policy cosmetic_items_select on public.cosmetic_items for select to authenticated using (true);

create policy user_cosmetics_select_own on public.user_cosmetics for select to authenticated
  using (user_id = (select auth.uid()));
create policy user_achievements_select_own on public.user_achievements for select to authenticated
  using (user_id = (select auth.uid()));
create policy season_results_select_own on public.season_results for select to authenticated
  using (user_id = (select auth.uid()));
create policy coin_events_select_own on public.coin_events for select to authenticated
  using (user_id = (select auth.uid()));

-- This project doesn't auto-grant table privileges (see 20261116000001_grants.sql).
revoke all on public.team_goals, public.announcements, public.h2h_challenges, public.team_challenges,
  public.team_podiums, public.achievements, public.cosmetic_items, public.user_cosmetics,
  public.user_achievements, public.season_results, public.coin_events from anon, authenticated;
grant all on public.team_goals, public.announcements, public.h2h_challenges, public.team_challenges,
  public.team_podiums, public.achievements, public.cosmetic_items, public.user_cosmetics,
  public.user_achievements, public.season_results, public.coin_events to service_role;
grant select on public.team_goals, public.announcements, public.h2h_challenges, public.team_challenges,
  public.team_podiums, public.achievements, public.cosmetic_items, public.user_cosmetics,
  public.user_achievements, public.season_results, public.coin_events to authenticated;

-- Users may no longer change role (team-action set_account_role) or equipped_* (cosmetics-action).
-- id stays updatable because the client sends the full row; RLS with check pins it to auth.uid().
revoke update on public.profiles from authenticated;
grant update (id, display_name, timezone, avatar_base, break_every_min, break_len_min, daily_screen_cap_min,
  reminder_lead_min) on public.profiles to authenticated;

-- Realtime: team members and the owner receive new announcements (RLS filtered).
alter publication supabase_realtime add table public.announcements;

-- Assistants read their team's blocks too (Team page > member's assigned plan), same filtering as the owner.
create function public.is_staff_of(p_user uuid)
returns boolean
language sql stable security definer
set search_path = ''
as $$
  select public.is_coach_of(p_user) or exists (
    select 1
    from public.team_members me
    join public.team_members m on m.team_id = me.team_id
    where me.user_id = auth.uid() and me.team_role = 'assistant' and m.user_id = p_user
  );
$$;
revoke execute on function public.is_staff_of(uuid) from public, anon;
grant execute on function public.is_staff_of(uuid) to authenticated, service_role;

create or replace view public.coach_team_blocks as
select
  b.id, b.user_id, b.title, b.category, b.weekday, b.start_time, b.duration_min,
  case when b.assigned_by is not null then b.notes end as notes,
  b.assigned_by, b.source_template_id, b.source_template_block_id, b.active, b.created_at, b.updated_at
from public.schedule_blocks b
where public.is_staff_of(b.user_id);
