-- Who stopped a dispatch, and when.
--
-- Cancelling is the reason Clip holds mail itself. A scheduled dispatch sits here as pending
-- deliveries until its time, so stopping it is an update to rows Clip owns, and it stops that one
-- dispatch and nothing else. Handing the same mailout to Mailgun early put it in a queue that
-- could only be cleared a whole sending domain at a time.
--
-- A cancelled dispatch keeps its rows. Deliveries that had not been sent become cancelled;
-- those already with the courier keep the status they earned, so the record of who was reached
-- before the cancel survives it.
--
-- Holding is a pause: the dispatch stops being offered to workers until it is released, and
-- nothing about its deliveries changes.

alter table public.dispatch
    add column dispatch_held_at       timestamptz,
    add column dispatch_held_by       varchar(254),
    add column dispatch_cancelled_at  timestamptz,
    add column dispatch_cancelled_by  varchar(254);

comment on column public.dispatch.dispatch_held_at is
    'When the dispatch was last put on hold. Kept after a release, as a record that it was held.';
comment on column public.dispatch.dispatch_held_by is
    'Who put it on hold: the client and key prefix, as handle/prefix.';
comment on column public.dispatch.dispatch_cancelled_at is
    'When the dispatch was cancelled. A cancelled dispatch is never sent again.';
comment on column public.dispatch.dispatch_cancelled_by is
    'Who cancelled it: the client and key prefix, as handle/prefix.';
