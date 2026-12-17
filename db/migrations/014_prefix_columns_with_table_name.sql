-- Columns that start with their table's whole name.
--
-- Every column starts with the name of its table, apart from foreign keys. Two tables shortened
-- theirs: delivery_event used event_, and dispatch_attachment used attachment_. A boolean also
-- says what it is with is_, and a handle is 100 wide wherever one is stored.
--
-- Renaming a column carries its comment, its indexes and its check constraints with it.

alter table public.delivery_event rename column event_courier            to delivery_event_courier;
alter table public.delivery_event rename column event_type               to delivery_event_type;
alter table public.delivery_event rename column event_severity           to delivery_event_severity;
alter table public.delivery_event rename column event_courier_message_id to delivery_event_courier_message_id;
alter table public.delivery_event rename column event_recipient          to delivery_event_recipient;
alter table public.delivery_event rename column event_reason             to delivery_event_reason;
alter table public.delivery_event rename column event_code               to delivery_event_code;
alter table public.delivery_event rename column event_occurred_at        to delivery_event_occurred_at;
alter table public.delivery_event rename column event_received_at        to delivery_event_received_at;
alter table public.delivery_event rename column event_token              to delivery_event_token;
alter table public.delivery_event rename column event_payload            to delivery_event_payload;

alter table public.dispatch_attachment rename column attachment_id           to dispatch_attachment_id;
alter table public.dispatch_attachment rename column attachment_name         to dispatch_attachment_name;
alter table public.dispatch_attachment rename column attachment_disposition  to dispatch_attachment_disposition;
alter table public.dispatch_attachment rename column attachment_content_id   to dispatch_attachment_content_id;
alter table public.dispatch_attachment rename column attachment_content_type to dispatch_attachment_content_type;
alter table public.dispatch_attachment rename column attachment_size         to dispatch_attachment_size;
alter table public.dispatch_attachment rename column attachment_sha256       to dispatch_attachment_sha256;
alter table public.dispatch_attachment rename column attachment_created_at   to dispatch_attachment_created_at;

alter table public.delivery rename column delivery_past_allow_list to delivery_is_past_allow_list;

alter table public.client alter column client_handle type character varying(100);

-- PostgreSQL 18 names each not-null constraint after its column and does not rename it with the
-- column. An older server keeps no such constraints, and the loop finds nothing there.
do $$
declare
    r record;
begin
    for r in
        select c.conrelid::regclass as tbl, c.conname,
               t.relname || '_' || a.attname || '_not_null' as wanted
        from pg_constraint c
        join pg_class t on t.oid = c.conrelid
        join pg_attribute a on a.attrelid = c.conrelid and a.attnum = c.conkey[1]
        where c.contype = 'n'
          and c.conrelid in ('public.delivery_event'::regclass,
                             'public.dispatch_attachment'::regclass,
                             'public.delivery'::regclass)
          and c.conname <> t.relname || '_' || a.attname || '_not_null'
          and length(t.relname || '_' || a.attname || '_not_null') <= 63
    loop
        execute format('alter table %s rename constraint %I to %I', r.tbl, r.conname, r.wanted);
    end loop;
end
$$;
