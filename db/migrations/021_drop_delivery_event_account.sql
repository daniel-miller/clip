-- An event no longer records which Mailgun account it came from.
--
-- A deployment connects to one Mailgun account, so every event it takes comes from that
-- account and the column says nothing. Clip stopped reading and writing it in the version
-- that made the connection to one account, so that version still runs without it. An earlier
-- one does not: going back past it needs a database restored from before this migration.

alter table public.delivery_event
    drop column delivery_event_account;
