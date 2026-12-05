-- Ride Ledger: Supabase schema, roles and row-level security.
-- Run once in the Supabase dashboard: SQL Editor > New query > paste > Run.
-- Safe to re-run: it uses "if not exists" / "or replace" where Postgres allows it.

-- ---------------------------------------------------------------------------
-- Tables
-- ---------------------------------------------------------------------------

-- Club riders (the master list). Holds sensitive data: phone numbers, blood group.
create table if not exists public.riders (
  id               uuid primary key default gen_random_uuid(),
  name             text not null check (length(trim(name)) between 1 and 60),
  vehicle          text not null check (length(trim(vehicle)) between 1 and 80),
  intercom         text check (intercom is null or length(intercom) <= 40),
  blood_group      text not null check (blood_group in ('A+','A-','B+','B-','AB+','AB-','O+','O-','Unknown')),
  phone            text not null check (length(phone) <= 20),
  emergency_phone  text not null check (length(emergency_phone) <= 60),
  email            text check (email is null or email like '%_@_%'),
  club_role        text not null default 'member' check (club_role in ('member','admin')),
  created_at       timestamptz not null default now(),
  updated_at       timestamptz not null default now()
);
create unique index if not exists riders_name_unique on public.riders (lower(name));
-- Columns added after the first release (no-ops on a fresh install).
alter table public.riders add column if not exists email text check (email is null or email like '%_@_%');
alter table public.riders add column if not exists club_role text not null default 'member' check (club_role in ('member','admin'));
create unique index if not exists riders_email_unique on public.riders (lower(email)) where email is not null;

-- One row per signed-in person. role decides what they can do.
--   admin  : plans rides, manages the master list and people
--   member : sees rides; sees the rider sheet and expenses of rides they are on;
--            logs expenses on rides where they are the accountant
-- rider_id links the login to a rider on the master list (set by an admin).
create table if not exists public.profiles (
  id         uuid primary key references auth.users (id) on delete cascade,
  email      text not null,
  role       text not null default 'member' check (role in ('admin','member')),
  rider_id   uuid unique references public.riders (id) on delete set null,
  created_at timestamptz not null default now()
);

create table if not exists public.rides (
  id             uuid primary key default gen_random_uuid(),
  name           text check (name is null or length(name) <= 80),
  from_place     text not null check (length(trim(from_place)) between 1 and 60),
  to_place       text not null check (length(trim(to_place)) between 1 and 60),
  start_date     date not null,
  end_date       date not null,
  accountant_id  uuid references public.riders (id) on delete set null,
  created_at     timestamptz not null default now(),
  updated_at     timestamptz not null default now(),
  check (end_date >= start_date),
  check (lower(trim(from_place)) <> lower(trim(to_place)))
);

create table if not exists public.ride_riders (
  ride_id  uuid not null references public.rides (id) on delete cascade,
  rider_id uuid not null references public.riders (id) on delete restrict,
  primary key (ride_id, rider_id)
);
create index if not exists ride_riders_rider_idx on public.ride_riders (rider_id);

create table if not exists public.expenses (
  id           uuid primary key default gen_random_uuid(),
  ride_id      uuid not null references public.rides (id) on delete cascade,
  spent_on     date not null,
  category     text not null check (category in ('Fuel','Stay','Food','Tolls & permits','Support vehicle','Repairs','Other')),
  description  text check (description is null or length(description) <= 200),
  amount       numeric(12,2) not null check (amount > 0),
  paid_by      uuid references public.riders (id) on delete set null,
  created_by   uuid default auth.uid() references auth.users (id) on delete set null,
  created_at   timestamptz not null default now()
);
create index if not exists expenses_ride_idx on public.expenses (ride_id);

-- The accountant must be one of the ride's riders. Checked when the ride's
-- accountant or rider list changes; deferred, so a ride and its riders can be
-- saved in any order within one transaction.
-- One trigger function per table.
create or replace function public.check_accountant_rides() returns trigger
language plpgsql as $$
begin
  if new.accountant_id is not null and not exists (
    select 1 from public.ride_riders rr where rr.ride_id = new.id and rr.rider_id = new.accountant_id
  ) then
    raise exception 'The accountant must be one of this ride''s riders.';
  end if;
  return null;
end $$;

create or replace function public.check_accountant_ride_riders() returns trigger
language plpgsql as $$
declare rid uuid := coalesce(old.ride_id, new.ride_id);
begin
  if exists (
    select 1 from public.rides r
    where r.id = rid and r.accountant_id is not null
      and not exists (select 1 from public.ride_riders rr where rr.ride_id = r.id and rr.rider_id = r.accountant_id)
  ) then
    raise exception 'The accountant must be one of this ride''s riders.';
  end if;
  return null;
end $$;

drop trigger if exists rides_accountant_check on public.rides;
create constraint trigger rides_accountant_check
  after insert or update of accountant_id on public.rides
  deferrable initially deferred
  for each row execute function public.check_accountant_rides();

drop trigger if exists ride_riders_accountant_check on public.ride_riders;
create constraint trigger ride_riders_accountant_check
  after delete on public.ride_riders
  deferrable initially deferred
  for each row execute function public.check_accountant_ride_riders();

-- ---------------------------------------------------------------------------
-- Logins and riders.
-- A profile is created for every sign-up. The very first person becomes the
-- admin. Once someone has confirmed their email, their login is linked to the
-- rider on the master list with the same email, and they get that rider's
-- club role (member or admin). Admins can also link logins by hand on the
-- People page. A linked login and its rider always share the same role.
-- ---------------------------------------------------------------------------
create or replace function public.link_rider_for(p_user uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  update profiles p set rider_id = r.id
  from riders r, auth.users u
  where p.id = p_user and u.id = p_user
    and u.email_confirmed_at is not null
    and p.rider_id is null
    and r.email is not null and lower(r.email) = lower(u.email)
    and not exists (select 1 from profiles o where o.rider_id = r.id);
end $$;
revoke all on function public.link_rider_for(uuid) from public, anon, authenticated;

create or replace function public.handle_new_user() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  insert into public.profiles (id, email, role)
  values (new.id, new.email,
          case when exists (select 1 from public.profiles where role = 'admin') then 'member' else 'admin' end);
  perform public.link_rider_for(new.id);
  return new;
end $$;

drop trigger if exists on_auth_user_created on auth.users;
create trigger on_auth_user_created
  after insert on auth.users
  for each row execute function public.handle_new_user();

create or replace function public.handle_user_confirmed() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  update public.profiles set email = new.email where id = new.id and email is distinct from new.email;
  perform public.link_rider_for(new.id);
  return new;
end $$;

drop trigger if exists on_auth_user_confirmed on auth.users;
create trigger on_auth_user_confirmed
  after update of email_confirmed_at, email on auth.users
  for each row execute function public.handle_user_confirmed();

-- When a login is linked to an admin rider, the login becomes an admin.
create or replace function public.profile_take_rider_role() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.rider_id is not null and new.rider_id is distinct from old.rider_id
     and exists (select 1 from riders where id = new.rider_id and club_role = 'admin') then
    new.role := 'admin';
  end if;
  return new;
end $$;

drop trigger if exists profiles_take_rider_role on public.profiles;
create trigger profiles_take_rider_role
  before update of rider_id on public.profiles
  for each row execute function public.profile_take_rider_role();

-- A login's role is copied to its rider ...
create or replace function public.profile_sync_rider() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.rider_id is not null then
    update riders set club_role = new.role where id = new.rider_id and club_role is distinct from new.role;
  end if;
  return null;
end $$;

drop trigger if exists profiles_sync_rider on public.profiles;
create trigger profiles_sync_rider
  after update of role, rider_id on public.profiles
  for each row execute function public.profile_sync_rider();

-- ... and a rider's club role to its login. Adding or changing a rider's
-- email links a confirmed login with that email.
create or replace function public.rider_sync_profile() returns trigger
language plpgsql security definer set search_path = public as $$
declare p uuid;
begin
  update profiles set role = new.club_role where rider_id = new.id and role is distinct from new.club_role;
  if new.email is not null and (tg_op = 'INSERT' or new.email is distinct from old.email) then
    for p in select id from profiles where lower(email) = lower(new.email) and rider_id is null loop
      perform link_rider_for(p);
    end loop;
  end if;
  return null;
end $$;

drop trigger if exists riders_sync_profile on public.riders;
create trigger riders_sync_profile
  after insert or update of club_role, email on public.riders
  for each row execute function public.rider_sync_profile();

-- Keep at least one admin, so the club can never lock itself out.
create or replace function public.keep_one_admin() returns trigger
language plpgsql as $$
begin
  if old.role = 'admin' and (tg_op = 'DELETE' or new.role <> 'admin')
     and not exists (select 1 from public.profiles where role = 'admin' and id <> old.id) then
    raise exception 'The club needs at least one admin.';
  end if;
  return coalesce(new, old);
end $$;

drop trigger if exists profiles_keep_one_admin on public.profiles;
create trigger profiles_keep_one_admin
  before update of role or delete on public.profiles
  for each row execute function public.keep_one_admin();

-- ---------------------------------------------------------------------------
-- Helper functions used by the policies (security definer, so they can read
-- profiles without tripping over profiles' own policies).
-- ---------------------------------------------------------------------------
create or replace function public.is_admin() returns boolean
language sql stable security definer set search_path = public as $$
  select exists (select 1 from profiles where id = auth.uid() and role = 'admin');
$$;

create or replace function public.my_rider_id() returns uuid
language sql stable security definer set search_path = public as $$
  select rider_id from profiles where id = auth.uid();
$$;

create or replace function public.on_ride(p_ride uuid) returns boolean
language sql stable security definer set search_path = public as $$
  select exists (select 1 from ride_riders where ride_id = p_ride and rider_id = my_rider_id());
$$;

create or replace function public.is_accountant(p_ride uuid) returns boolean
language sql stable security definer set search_path = public as $$
  select exists (select 1 from rides where id = p_ride and accountant_id is not null and accountant_id = my_rider_id());
$$;

create or replace function public.shares_ride_with(p_rider uuid) returns boolean
language sql stable security definer set search_path = public as $$
  select exists (
    select 1 from ride_riders a join ride_riders b on a.ride_id = b.ride_id
    where a.rider_id = my_rider_id() and b.rider_id = p_rider
  );
$$;

-- ---------------------------------------------------------------------------
-- Row-level security
-- ---------------------------------------------------------------------------
alter table public.riders      enable row level security;
alter table public.profiles    enable row level security;
alter table public.rides       enable row level security;
alter table public.ride_riders enable row level security;
alter table public.expenses    enable row level security;

-- Nothing is readable without signing in.
revoke all on all tables in schema public from anon;

-- riders: admins see and change everyone; a member sees themself and the
-- riders they share a ride with (that is what the rider sheet needs).
drop policy if exists riders_select on public.riders;
create policy riders_select on public.riders for select to authenticated
  using (is_admin() or id = my_rider_id() or shares_ride_with(id));
drop policy if exists riders_write on public.riders;
create policy riders_write on public.riders for all to authenticated
  using (is_admin()) with check (is_admin());

-- profiles: you see your own row; admins see and change all rows.
-- Nobody but an admin can change a role or a rider link.
drop policy if exists profiles_select on public.profiles;
create policy profiles_select on public.profiles for select to authenticated
  using (id = auth.uid() or is_admin());
drop policy if exists profiles_update on public.profiles;
create policy profiles_update on public.profiles for update to authenticated
  using (is_admin()) with check (is_admin());
drop policy if exists profiles_delete on public.profiles;
create policy profiles_delete on public.profiles for delete to authenticated
  using (is_admin() and id <> auth.uid());

-- rides and who is on them: every signed-in club member can see the calendar;
-- only admins plan rides.
drop policy if exists rides_select on public.rides;
create policy rides_select on public.rides for select to authenticated using (true);
drop policy if exists rides_write on public.rides;
create policy rides_write on public.rides for all to authenticated
  using (is_admin()) with check (is_admin());

drop policy if exists ride_riders_select on public.ride_riders;
create policy ride_riders_select on public.ride_riders for select to authenticated using (true);
drop policy if exists ride_riders_write on public.ride_riders;
create policy ride_riders_write on public.ride_riders for all to authenticated
  using (is_admin()) with check (is_admin());

-- expenses: riders on the ride can see them; the ride's accountant and admins
-- can add, change and delete them.
drop policy if exists expenses_select on public.expenses;
create policy expenses_select on public.expenses for select to authenticated
  using (is_admin() or on_ride(ride_id));
drop policy if exists expenses_insert on public.expenses;
create policy expenses_insert on public.expenses for insert to authenticated
  with check (is_admin() or is_accountant(ride_id));
drop policy if exists expenses_update on public.expenses;
create policy expenses_update on public.expenses for update to authenticated
  using (is_admin() or is_accountant(ride_id)) with check (is_admin() or is_accountant(ride_id));
drop policy if exists expenses_delete on public.expenses;
create policy expenses_delete on public.expenses for delete to authenticated
  using (is_admin() or is_accountant(ride_id));

-- ---------------------------------------------------------------------------
-- Save a ride and its rider list in one transaction (called from the app).
-- security invoker: the caller's RLS still applies, so only admins succeed.
-- ---------------------------------------------------------------------------
create or replace function public.save_ride(
  p_id uuid, p_name text, p_from text, p_to text, p_start date, p_end date,
  p_rider_ids uuid[], p_accountant uuid
) returns uuid
language plpgsql security invoker set search_path = public as $$
declare v_id uuid := p_id;
begin
  if not is_admin() then raise exception 'Only admins can plan rides.'; end if;
  if coalesce(array_length(p_rider_ids, 1), 0) = 0 then raise exception 'Pick at least one rider.'; end if;
  if p_accountant is null or not (p_accountant = any (p_rider_ids)) then
    raise exception 'Choose an accountant from this ride''s riders.';
  end if;

  if v_id is null then
    insert into rides (name, from_place, to_place, start_date, end_date, accountant_id)
    values (nullif(trim(p_name), ''), trim(p_from), trim(p_to), p_start, p_end, p_accountant)
    returning id into v_id;
  else
    update rides set name = nullif(trim(p_name), ''), from_place = trim(p_from), to_place = trim(p_to),
      start_date = p_start, end_date = p_end, accountant_id = p_accountant, updated_at = now()
    where id = v_id;
    if not found then raise exception 'That ride no longer exists.'; end if;
    delete from ride_riders where ride_id = v_id and not (rider_id = any (p_rider_ids));
  end if;

  insert into ride_riders (ride_id, rider_id)
  select v_id, unnest(p_rider_ids)
  on conflict do nothing;
  return v_id;
end $$;

revoke all on function public.save_ride(uuid, text, text, text, date, date, uuid[], uuid) from anon, public;
grant execute on function public.save_ride(uuid, text, text, text, date, date, uuid[], uuid) to authenticated;
