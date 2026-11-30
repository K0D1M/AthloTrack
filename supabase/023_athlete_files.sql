-- 023: «Αρχεία». The coach sends an athlete Excel files (.xlsx); the athlete reads them in the app.
-- The file itself lives in the private storage bucket "athlete-files" at {athlete_id}/{file_id}.xlsx;
-- the table keeps its title and when it was read. Safe to run again.

-- ---------------------------------------------------------------------------
-- 1. Table
-- ---------------------------------------------------------------------------
create table if not exists athlete_files (
  id           uuid primary key default gen_random_uuid(),
  athlete_id   uuid not null references athletes(id) on delete cascade,
  title        text not null check (length(btrim(title)) > 0),
  file_name    text not null default '',
  storage_path text not null,
  size_bytes   integer not null default 0,
  created_by   uuid references coaches(id) on delete set null,
  created_at   timestamptz not null default now(),
  -- Set by the athlete through mark_athlete_file_read: the «Νέο» dot goes.
  read_at      timestamptz
);
create index if not exists idx_athlete_files_athlete on athlete_files (athlete_id, created_at desc);

alter table notifications add column if not exists related_athlete_file_id uuid
  references athlete_files(id) on delete set null;

grant select, insert, delete on athlete_files to authenticated;

-- ---------------------------------------------------------------------------
-- 2. Who sees what
-- ---------------------------------------------------------------------------
alter table athlete_files enable row level security;

-- The coach adds, reads and deletes files of their own athletes. No update.
drop policy if exists coach_read_athlete_files on athlete_files;
create policy coach_read_athlete_files on athlete_files
  for select using (athlete_id in (select id from athletes where coach_id = auth_coach_id()));
drop policy if exists coach_insert_athlete_files on athlete_files;
create policy coach_insert_athlete_files on athlete_files
  for insert with check (
    athlete_id in (select id from athletes where coach_id = auth_coach_id())
    and read_at is null
    and storage_path like athlete_id::text || '/%');
drop policy if exists coach_delete_athlete_files on athlete_files;
create policy coach_delete_athlete_files on athlete_files
  for delete using (athlete_id in (select id from athletes where coach_id = auth_coach_id()));

-- The athlete reads only their own.
drop policy if exists athlete_read_own_files on athlete_files;
create policy athlete_read_own_files on athlete_files
  for select using (athlete_id = auth_athlete_id());

-- The sender is always the signed-in coach, the time the server's.
create or replace function guard_athlete_file() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  new.created_by := auth_coach_id();
  new.created_at := now();
  new.read_at := null;
  return new;
end $$;

drop trigger if exists trg_guard_athlete_file on athlete_files;
create trigger trg_guard_athlete_file before insert on athlete_files
  for each row execute function guard_athlete_file();

-- The athlete opened it.
create or replace function mark_athlete_file_read(p_file uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  update athlete_files set read_at = now()
  where id = p_file and athlete_id = auth_athlete_id() and read_at is null;
end $$;

revoke all on function mark_athlete_file_read(uuid) from public, anon;
grant execute on function mark_athlete_file_read(uuid) to authenticated;

-- ---------------------------------------------------------------------------
-- 3. Storage: private bucket, Excel only, 10 MB at most
-- ---------------------------------------------------------------------------
insert into storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
values ('athlete-files', 'athlete-files', false, 10485760,
        array['application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'])
on conflict (id) do update
  set public = false, file_size_limit = excluded.file_size_limit, allowed_mime_types = excluded.allowed_mime_types;

-- The coach: their athletes' folders. The athlete: their own folder, read only.
drop policy if exists coach_manage_athlete_files on storage.objects;
create policy coach_manage_athlete_files on storage.objects
  for all using (bucket_id = 'athlete-files'
    and (storage.foldername(name))[1] in (select a.id::text from athletes a where a.coach_id = auth_coach_id()))
  with check (bucket_id = 'athlete-files'
    and (storage.foldername(name))[1] in (select a.id::text from athletes a where a.coach_id = auth_coach_id()));

drop policy if exists athlete_read_own_files_storage on storage.objects;
create policy athlete_read_own_files_storage on storage.objects
  for select using (bucket_id = 'athlete-files' and (storage.foldername(name))[1] = auth_athlete_id()::text);

-- ---------------------------------------------------------------------------
-- 4. Notification: «νέο αρχείο» to the athlete
-- ---------------------------------------------------------------------------
create or replace function notify_new_athlete_file() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  insert into notifications (athlete_id, recipient, type, message, related_athlete_file_id)
  select new.athlete_id, 'athlete', 'new_file',
         'Ο ' || c.full_name || ' σου έστειλε το αρχείο «' || new.title || '»', new.id
  from coaches c where c.id = new.created_by;
  return new;
end $$;

drop trigger if exists trg_notify_new_athlete_file on athlete_files;
create trigger trg_notify_new_athlete_file after insert on athlete_files
  for each row execute function notify_new_athlete_file();
