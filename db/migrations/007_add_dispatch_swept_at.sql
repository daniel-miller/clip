-- When a finished dispatch had its bulk removed.
--
-- Clip keeps what happened to every recipient for as long as the row exists. What it does not
-- need for long is the mail itself: the html of each message and the files sent with it. One
-- 20,000-recipient mailout with a rendered body per recipient measured 427 MB, and the server
-- this runs on has filled a disk before.
--
-- So some days after a dispatch is completed or cancelled (Clip:Worker:RetainDays), the worker
-- clears its bodies and deletes its files, and stamps the dispatch here. The dispatch, its
-- deliveries, their statuses, subjects, errors and courier message ids all stay.

alter table public.dispatch
    add column dispatch_swept_at  timestamptz;

-- The sweep's own question: which finished dispatches still carry their bulk.
create index ix_dispatch_unswept on public.dispatch (dispatch_completed_at, dispatch_cancelled_at)
    where dispatch_swept_at is null and dispatch_state in ('completed', 'cancelled');

comment on column public.dispatch.dispatch_swept_at is
    'When the bodies and files of this dispatch were removed to save space. Null while it still '
        'has them. Statuses, subjects and courier message ids are never removed.';
