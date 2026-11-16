-- Seed templates (FR-6). Fixed ids so clients and tests can reference them.
-- Block durations sum exactly to each template's target hours.

insert into public.templates (id, name, description, target_hours_week, created_by, is_seed) values
  ('00000000-0000-4000-8000-000000000001', 'Ranked Grind',
   'Climb the ladder: long ranked sessions most evenings, short mechanics warmup and loss review, plus workouts and recovery to stay sharp.',
   20, null, true),
  ('00000000-0000-4000-8000-000000000002', 'Mechanics Focus',
   'Deliberate practice first: aim, movement and custom drills almost daily, with ranked sessions to apply them and regular strength work.',
   15, null, true),
  ('00000000-0000-4000-8000-000000000003', 'Tournament Prep',
   'Team-focused week before an event: scrims, opponent and scrim review, strategy practice, a mock match, and deliberate recovery.',
   25, null, true),
  ('00000000-0000-4000-8000-000000000004', 'Balanced Athlete',
   'A sustainable week for students: moderate play, focused practice and review, and as much attention on fitness and rest as on games.',
   12, null, true);

insert into public.template_blocks (template_id, title, category, weekday, start_time, duration_min)
select t.id, b.title, b.category::public.block_category, b.weekday, b.start_time::time, b.duration_min
from (values
  -- Ranked Grind: 1200 min
  ('Ranked Grind', 'Morning workout',        'Physical',  1, '07:30', 45),
  ('Ranked Grind', 'Ranked session',         'Game',      1, '18:00', 180),
  ('Ranked Grind', 'VOD review: losses',     'Review',    2, '17:00', 60),
  ('Ranked Grind', 'Ranked session',         'Game',      2, '18:30', 180),
  ('Ranked Grind', 'Morning workout',        'Physical',  3, '07:30', 45),
  ('Ranked Grind', 'Mechanics warmup',       'Mechanics', 3, '18:00', 60),
  ('Ranked Grind', 'Ranked session',         'Game',      3, '19:15', 150),
  ('Ranked Grind', 'Ranked session',         'Game',      4, '18:00', 180),
  ('Ranked Grind', 'Morning workout',        'Physical',  5, '07:30', 45),
  ('Ranked Grind', 'Ranked session',         'Game',      5, '18:00', 180),
  ('Ranked Grind', 'Stretch and mobility',   'Recovery',  6, '11:00', 30),
  ('Ranked Grind', 'Rest day walk',          'Recovery',  7, '10:00', 45),
  -- Mechanics Focus: 900 min
  ('Mechanics Focus', 'Aim training',              'Mechanics', 1, '17:00', 90),
  ('Mechanics Focus', 'Apply it: unrated games',   'Game',      1, '18:45', 60),
  ('Mechanics Focus', 'Strength workout',          'Physical',  2, '07:30', 45),
  ('Mechanics Focus', 'Movement drills',           'Mechanics', 2, '17:00', 90),
  ('Mechanics Focus', 'VOD review: mechanics',     'Review',    3, '17:00', 60),
  ('Mechanics Focus', 'Ranked session',            'Game',      3, '18:15', 90),
  ('Mechanics Focus', 'Strength workout',          'Physical',  4, '07:30', 45),
  ('Mechanics Focus', 'Aim training',              'Mechanics', 4, '17:00', 90),
  ('Mechanics Focus', 'Tracking and flick drills', 'Mechanics', 5, '17:00', 60),
  ('Mechanics Focus', 'Ranked session',            'Game',      5, '18:15', 90),
  ('Mechanics Focus', 'Cardio',                    'Physical',  6, '10:00', 60),
  ('Mechanics Focus', 'Custom game drills',        'Mechanics', 6, '14:00', 90),
  ('Mechanics Focus', 'Stretch and mobility',      'Recovery',  7, '11:00', 30),
  -- Tournament Prep: 1500 min
  ('Tournament Prep', 'Morning workout',           'Physical',  1, '07:30', 45),
  ('Tournament Prep', 'Opponent VOD review',       'Review',    1, '17:00', 90),
  ('Tournament Prep', 'Team scrims',               'Game',      1, '19:00', 180),
  ('Tournament Prep', 'Warmup drills',             'Mechanics', 2, '17:00', 60),
  ('Tournament Prep', 'Team scrims',               'Game',      2, '18:15', 180),
  ('Tournament Prep', 'Morning workout',           'Physical',  3, '07:30', 45),
  ('Tournament Prep', 'Scrim review',              'Review',    3, '17:00', 90),
  ('Tournament Prep', 'Team scrims',               'Game',      3, '19:00', 180),
  ('Tournament Prep', 'Warmup drills',             'Mechanics', 4, '17:00', 60),
  ('Tournament Prep', 'Strategy practice',         'Game',      4, '18:15', 120),
  ('Tournament Prep', 'Morning workout',           'Physical',  5, '07:30', 45),
  ('Tournament Prep', 'Team scrims',               'Game',      5, '18:00', 180),
  ('Tournament Prep', 'Warmup drills',             'Mechanics', 6, '10:00', 60),
  ('Tournament Prep', 'Mock tournament match',     'Game',      6, '11:30', 90),
  ('Tournament Prep', 'Stretch and mobility',      'Recovery',  7, '11:00', 45),
  ('Tournament Prep', 'Mental prep and breathing', 'Recovery',  7, '15:00', 30),
  -- Balanced Athlete: 720 min
  ('Balanced Athlete', 'Morning workout',      'Physical',  1, '07:30', 45),
  ('Balanced Athlete', 'Ranked session',       'Game',      1, '18:00', 90),
  ('Balanced Athlete', 'Aim training',         'Mechanics', 2, '17:00', 45),
  ('Balanced Athlete', 'VOD review',           'Review',    2, '18:00', 45),
  ('Balanced Athlete', 'Morning workout',      'Physical',  3, '07:30', 45),
  ('Balanced Athlete', 'Ranked session',       'Game',      3, '18:00', 90),
  ('Balanced Athlete', 'Aim training',         'Mechanics', 4, '17:00', 45),
  ('Balanced Athlete', 'Wind-down stretch',    'Recovery',  4, '21:30', 30),
  ('Balanced Athlete', 'Morning workout',      'Physical',  5, '07:30', 45),
  ('Balanced Athlete', 'Ranked session',       'Game',      5, '18:00', 90),
  ('Balanced Athlete', 'Cardio or sport',      'Physical',  6, '10:00', 60),
  ('Balanced Athlete', 'Casual games',         'Game',      6, '15:00', 60),
  ('Balanced Athlete', 'Stretch and mobility', 'Recovery',  7, '11:00', 30)
) as b(template_name, title, category, weekday, start_time, duration_min)
join public.templates t on t.name = b.template_name and t.is_seed;

do $$
declare r record;
begin
  for r in
    select t.name, t.target_hours_week * 60 as target, sum(b.duration_min) as total,
           bool_or(b.category = 'Physical') as has_physical, bool_or(b.category = 'Recovery') as has_recovery
    from public.templates t join public.template_blocks b on b.template_id = t.id
    where t.is_seed group by t.id
  loop
    if r.total <> r.target or not r.has_physical or not r.has_recovery then
      raise exception 'Seed template % is invalid (% of % min)', r.name, r.total, r.target;
    end if;
  end loop;
end;
$$;
