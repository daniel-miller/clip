-- A client's domain no longer says whether its managers see mail Clip did not send.
--
-- There are no managers: everyone who may sign in is an operator, and sees every event. Clip
-- stopped reading and writing this column in the version that made that change, so that version
-- still runs without it. An earlier one does not: going back past it needs a database restored
-- from before this migration.

alter table public.client_domain
    drop column client_domain_shows_outside_mail;
