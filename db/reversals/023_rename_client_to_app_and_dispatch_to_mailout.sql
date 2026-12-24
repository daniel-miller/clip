-- Undoes db/migrations/023_rename_client_to_app_and_dispatch_to_mailout.sql, to go back to the
-- version before it. Nothing stored is lost either way: only names change.
--
-- Stop the API first, run this with psql as the owner of the tables, then deploy the older
-- version. It forgets that the migration ran, so a later version applies it again.

begin;

alter table public.app rename to client;
alter table public.app_key rename to client_key;
alter table public.app_domain rename to client_domain;
alter table public.app_always_deliver rename to client_always_deliver;
alter table public.mailout rename to dispatch;
alter table public.mailout_attachment rename to dispatch_attachment;

alter table public.client rename column app_id         to client_id;
alter table public.client rename column app_handle     to client_handle;
alter table public.client rename column app_name       to client_name;
alter table public.client rename column app_is_enabled to client_is_enabled;
alter table public.client rename column app_created_at to client_created_at;

alter table public.client_always_deliver rename column app_id                        to client_id;
alter table public.client_always_deliver rename column app_always_deliver_tag        to client_always_deliver_tag;
alter table public.client_always_deliver rename column app_always_deliver_is_added   to client_always_deliver_is_added;
alter table public.client_always_deliver rename column app_always_deliver_changed_by to client_always_deliver_changed_by;
alter table public.client_always_deliver rename column app_always_deliver_changed_at to client_always_deliver_changed_at;

alter table public.client_domain rename column app_id                to client_id;
alter table public.client_domain rename column app_domain_name       to client_domain_name;
alter table public.client_domain rename column app_domain_created_at to client_domain_created_at;

alter table public.client_key rename column app_key_id           to client_key_id;
alter table public.client_key rename column app_id               to client_id;
alter table public.client_key rename column app_key_prefix       to client_key_prefix;
alter table public.client_key rename column app_key_hash         to client_key_hash;
alter table public.client_key rename column app_key_label        to client_key_label;
alter table public.client_key rename column app_key_created_at   to client_key_created_at;
alter table public.client_key rename column app_key_last_used_at to client_key_last_used_at;
alter table public.client_key rename column app_key_revoked_at   to client_key_revoked_at;

alter table public.delivery rename column mailout_id to dispatch_id;

alter table public.dispatch rename column mailout_id             to dispatch_id;
alter table public.dispatch rename column app_id                 to client_id;
alter table public.dispatch rename column mailout_request_hash   to dispatch_request_hash;
alter table public.dispatch rename column mailout_label          to dispatch_label;
alter table public.dispatch rename column mailout_domain         to dispatch_domain;
alter table public.dispatch rename column mailout_from_name      to dispatch_from_name;
alter table public.dispatch rename column mailout_from_address   to dispatch_from_address;
alter table public.dispatch rename column mailout_reply_to       to dispatch_reply_to;
alter table public.dispatch rename column mailout_sender_address to dispatch_sender_address;
alter table public.dispatch rename column mailout_tag            to dispatch_tag;
alter table public.dispatch rename column mailout_variables      to dispatch_variables;
alter table public.dispatch rename column mailout_subject        to dispatch_subject;
alter table public.dispatch rename column mailout_html           to dispatch_html;
alter table public.dispatch rename column mailout_text           to dispatch_text;
alter table public.dispatch rename column mailout_send_at        to dispatch_send_at;
alter table public.dispatch rename column mailout_state          to dispatch_state;
alter table public.dispatch rename column mailout_delivery_count to dispatch_delivery_count;
alter table public.dispatch rename column mailout_created_at     to dispatch_created_at;
alter table public.dispatch rename column mailout_sealed_at      to dispatch_sealed_at;
alter table public.dispatch rename column mailout_completed_at   to dispatch_completed_at;
alter table public.dispatch rename column mailout_held_at        to dispatch_held_at;
alter table public.dispatch rename column mailout_held_by        to dispatch_held_by;
alter table public.dispatch rename column mailout_cancelled_at   to dispatch_cancelled_at;
alter table public.dispatch rename column mailout_cancelled_by   to dispatch_cancelled_by;
alter table public.dispatch rename column mailout_swept_at       to dispatch_swept_at;
alter table public.dispatch rename column mailout_priority       to dispatch_priority;

alter table public.dispatch_attachment rename column mailout_attachment_id           to dispatch_attachment_id;
alter table public.dispatch_attachment rename column mailout_id                      to dispatch_id;
alter table public.dispatch_attachment rename column mailout_attachment_name         to dispatch_attachment_name;
alter table public.dispatch_attachment rename column mailout_attachment_disposition  to dispatch_attachment_disposition;
alter table public.dispatch_attachment rename column mailout_attachment_content_id   to dispatch_attachment_content_id;
alter table public.dispatch_attachment rename column mailout_attachment_content_type to dispatch_attachment_content_type;
alter table public.dispatch_attachment rename column mailout_attachment_size         to dispatch_attachment_size;
alter table public.dispatch_attachment rename column mailout_attachment_sha256       to dispatch_attachment_sha256;
alter table public.dispatch_attachment rename column mailout_attachment_created_at   to dispatch_attachment_created_at;

alter table public.client rename constraint ck_app_handle to ck_client_handle;
alter table public.client_always_deliver rename constraint ck_app_always_deliver_tag to ck_client_always_deliver_tag;
alter table public.client_domain rename constraint ck_app_domain_name to ck_client_domain_name;
alter table public.client_key rename constraint ck_app_key_hash to ck_client_key_hash;
alter table public.client_key rename constraint ck_app_key_prefix to ck_client_key_prefix;
alter table public.dispatch rename constraint ck_mailout_delivery_count to ck_dispatch_delivery_count;
alter table public.dispatch rename constraint ck_mailout_request_hash to ck_dispatch_request_hash;
alter table public.dispatch rename constraint ck_mailout_state to ck_dispatch_state;
alter table public.dispatch_attachment rename constraint ck_mailout_attachment_content_id to ck_dispatch_attachment_content_id;
alter table public.dispatch_attachment rename constraint ck_mailout_attachment_disposition to ck_dispatch_attachment_disposition;
alter table public.dispatch_attachment rename constraint ck_mailout_attachment_sha256 to ck_dispatch_attachment_sha256;
alter table public.dispatch_attachment rename constraint ck_mailout_attachment_size to ck_dispatch_attachment_size;
alter table public.client rename constraint pk_app to pk_client;
alter table public.client_always_deliver rename constraint pk_app_always_deliver to pk_client_always_deliver;
alter table public.client_domain rename constraint pk_app_domain to pk_client_domain;
alter table public.client_key rename constraint pk_app_key to pk_client_key;
alter table public.dispatch rename constraint pk_mailout to pk_dispatch;
alter table public.dispatch_attachment rename constraint pk_mailout_attachment to pk_dispatch_attachment;
alter table public.client rename constraint ux_app_handle to ux_client_handle;
alter table public.client_key rename constraint ux_app_key_prefix to ux_client_key_prefix;
alter table public.dispatch_attachment rename constraint ux_mailout_attachment_name to ux_dispatch_attachment_name;
alter table public.client_always_deliver rename constraint fk_app_always_deliver_app to fk_client_always_deliver_client;
alter table public.client_domain rename constraint fk_app_domain_app to fk_client_domain_client;
alter table public.client_key rename constraint fk_app_key_app to fk_client_key_client;
alter table public.delivery rename constraint fk_delivery_mailout to fk_delivery_dispatch;
alter table public.dispatch_attachment rename constraint fk_mailout_attachment_mailout to fk_dispatch_attachment_dispatch;
alter table public.dispatch rename constraint fk_mailout_app to fk_dispatch_client;

alter index public.ix_app_key_app rename to ix_client_key_client;
alter index public.ix_delivery_mailout rename to ix_delivery_dispatch;
alter index public.ix_mailout_created rename to ix_dispatch_created;
alter index public.ix_mailout_unswept rename to ix_dispatch_unswept;
alter index public.ux_app_always_deliver_tag rename to ux_client_always_deliver_tag;
alter index public.ux_mailout_attachment_content_id rename to ux_dispatch_attachment_content_id;

-- PostgreSQL 18 names each not-null constraint after its table and column, and renames it with
-- neither. An older server keeps no such constraints, and the loop finds nothing there.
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
          and c.connamespace = 'public'::regnamespace
          and c.conname <> t.relname || '_' || a.attname || '_not_null'
          and c.conname ~ '(client|dispatch|app|mailout)'
          and length(t.relname || '_' || a.attname || '_not_null') <= 63
    loop
        execute format('alter table %s rename constraint %I to %I', r.tbl, r.conname, r.wanted);
    end loop;
end
$$;

comment on table public.client is
    'An application allowed to hand dispatches to Clip. One row per calling application.';
comment on column public.client.client_is_enabled is
    'False refuses every request from the client without deleting its history.';
comment on table public.client_always_deliver is
    'A change made in the web app to the tags of a client''s mail that reach their recipient past the allow-list, one message to a dispatch. Configuration''s Clip:Couriers:AlwaysDeliver rules are the defaults; no row means they stand.';
comment on column public.client_always_deliver.client_always_deliver_tag is
    'The tag the client puts on the dispatch, as it was written when the change was made. Matched without regard to case.';
comment on column public.client_always_deliver.client_always_deliver_is_added is
    'True when the tag is added to the client''s rules. False when it is one of configuration''s, taken away from this client.';
comment on table public.client_domain is
    'The sending domains a client may use. One row per client and domain.';
comment on table public.client_key is
    'A credential a client presents as a bearer token. Several may be live for one client, so a key can be rotated without an outage.';
comment on table public.delivery is
    'One dispatch''s message for one recipient, and what became of it.';
comment on column public.delivery.delivery_id is
    'The client''s own id for the recipient. No two deliveries share one, in a dispatch or across dispatches, because the courier quotes it back as clip-delivery-id in every event.';
comment on column public.delivery.delivery_number is
    'Counts up as deliveries are stored, so a dispatch''s recipients keep the order the client submitted them in. The id cannot do this, because it is the client''s own and carries no order. It is the cursor for paging and carries no other meaning.';
comment on column public.delivery.delivery_subject is
    'This recipient''s own subject. Null means the dispatch''s. The same holds for html and text.';
comment on column public.delivery.delivery_is_past_allow_list is
    'True when the message reached a recipient who is not on the deployment''s allow-list, because Clip:Couriers:AlwaysDeliver names the client and tag of its dispatch.';
comment on column public.delivery.delivery_reason_detail is
    'What the reason turned on. The allow-list entry for allowed-recipient, the tag for always-delivered and not-allowed, the number of messages in the dispatch for not-alone.';
comment on column public.delivery_event.delivery_event_payload is
    'Everything the courier sent, as it arrived. Removed with the message bodies when the dispatch is swept; the columns beside it stay.';
comment on table public.dispatch is
    'One message going to many recipients, handed to Clip whole by a client.';
comment on column public.dispatch.dispatch_id is
    'The client''s own id for the dispatch, for example the id of a mailout in the calling app. Submitting the same id again returns the existing dispatch instead of creating a second one.';
comment on column public.dispatch.dispatch_request_hash is
    'SHA-256 of the submitted content in a fixed order. A repeat of the id with a different hash is a different dispatch claiming the same id, and is refused.';
comment on column public.dispatch.dispatch_variables is
    'The client''s own name-value pairs, passed to the courier with every message and quoted back in every delivery event.';
comment on column public.dispatch.dispatch_send_at is
    'When the dispatch is due. Null means as soon as possible.';
comment on column public.dispatch.dispatch_delivery_count is
    'How many deliveries the dispatch holds, kept here so a listing does not count them.';
comment on column public.dispatch.dispatch_sealed_at is
    'When the client declared the dispatch complete. Only a sealed dispatch is ever sent.';
comment on column public.dispatch.dispatch_completed_at is
    'When the last delivery got an outcome and the dispatch stopped needing a worker.';
comment on column public.dispatch.dispatch_held_at is
    'When the dispatch was last put on hold. Kept after a release, as a record that it was held.';
comment on column public.dispatch.dispatch_held_by is
    'Who put it on hold: the client and key prefix, as handle/prefix.';
comment on column public.dispatch.dispatch_cancelled_at is
    'When the dispatch was cancelled. A cancelled dispatch is never sent again.';
comment on column public.dispatch.dispatch_cancelled_by is
    'Who cancelled it: the client and key prefix, as handle/prefix.';
comment on column public.dispatch.dispatch_swept_at is
    'When the bodies and files of this dispatch were removed to save space. Null while it still has them. Statuses, subjects and courier message ids are never removed.';
comment on column public.dispatch.dispatch_priority is
    'What the X-Priority header of every message in this dispatch says, as the client gave it. Null sends no such header.';
comment on table public.dispatch_attachment is
    'A file sent with every message of a dispatch. The bytes are on disk; this is the description.';

delete from public.migration
where filename = '023_rename_client_to_app_and_dispatch_to_mailout.sql';

commit;
