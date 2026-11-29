-- The UI uses no em or en dashes. AI-generated titles like 'Physical <en dash> Long Aerobic Run' become 'Physical: Long Aerobic Run'.
update public.schedule_blocks set title = regexp_replace(title, '\s*[–—]\s*', ': ', 'g') where title ~ '[–—]';
update public.quest_instances set title = regexp_replace(title, '\s*[–—]\s*', ': ', 'g') where title ~ '[–—]';
update public.template_blocks set title = regexp_replace(title, '\s*[–—]\s*', ': ', 'g') where title ~ '[–—]';
