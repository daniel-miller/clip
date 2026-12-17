-- An operator reads dispatches newest first, across every client, a page at a time. Until now
-- a dispatch was only ever looked up by its id or by its client's key, so nothing ordered them
-- by age. The id is in the index so that two dispatches created in the same instant still have
-- one order, which is what lets a page start exactly where the last one ended.

create index ix_dispatch_created
    on public.dispatch (dispatch_created_at desc, dispatch_id desc);
