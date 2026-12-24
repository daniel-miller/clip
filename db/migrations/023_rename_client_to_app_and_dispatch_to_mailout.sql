-- "Client" becomes "app", and "dispatch" becomes "mailout".
--
-- The people who run Clip read a client as a customer, and a dispatch means something else in
-- e-learning. The web app changed its words first; from here the tables use the same ones.
--
-- Only names change. No row is read or written, so it is quick on a table of any size.
--
-- The version before this one cannot run on the new names, nor this one on the old. Stop the API
-- while this runs: one that sends a message in between cannot record it, and sends it again. To
-- go back, run db/reversals/023_rename_client_to_app_and_dispatch_to_mailout.sql.

alter table public.client rename to app;
alter table public.client_key rename to app_key;
alter table public.client_domain rename to app_domain;
alter table public.client_always_deliver rename to app_always_deliver;
alter table public.dispatch rename to mailout;
alter table public.dispatch_attachment rename to mailout_attachment;

alter table public.app rename column client_id         to app_id;
alter table public.app rename column client_handle     to app_handle;
alter table public.app rename column client_name       to app_name;
alter table public.app rename column client_is_enabled to app_is_enabled;
alter table public.app rename column client_created_at to app_created_at;

alter table public.app_always_deliver rename column client_id                        to app_id;
alter table public.app_always_deliver rename column client_always_deliver_tag        to app_always_deliver_tag;
alter table public.app_always_deliver rename column client_always_deliver_is_added   to app_always_deliver_is_added;
alter table public.app_always_deliver rename column client_always_deliver_changed_by to app_always_deliver_changed_by;
alter table public.app_always_deliver rename column client_always_deliver_changed_at to app_always_deliver_changed_at;

alter table public.app_domain rename column client_id                to app_id;
alter table public.app_domain rename column client_domain_name       to app_domain_name;
alter table public.app_domain rename column client_domain_created_at to app_domain_created_at;

alter table public.app_key rename column client_key_id           to app_key_id;
alter table public.app_key rename column client_id               to app_id;
alter table public.app_key rename column client_key_prefix       to app_key_prefix;
alter table public.app_key rename column client_key_hash         to app_key_hash;
alter table public.app_key rename column client_key_label        to app_key_label;
alter table public.app_key rename column client_key_created_at   to app_key_created_at;
alter table public.app_key rename column client_key_last_used_at to app_key_last_used_at;
alter table public.app_key rename column client_key_revoked_at   to app_key_revoked_at;

alter table public.delivery rename column dispatch_id to mailout_id;

alter table public.mailout rename column dispatch_id             to mailout_id;
alter table public.mailout rename column client_id               to app_id;
alter table public.mailout rename column dispatch_request_hash   to mailout_request_hash;
alter table public.mailout rename column dispatch_label          to mailout_label;
alter table public.mailout rename column dispatch_domain         to mailout_domain;
alter table public.mailout rename column dispatch_from_name      to mailout_from_name;
alter table public.mailout rename column dispatch_from_address   to mailout_from_address;
alter table public.mailout rename column dispatch_reply_to       to mailout_reply_to;
alter table public.mailout rename column dispatch_sender_address to mailout_sender_address;
alter table public.mailout rename column dispatch_tag            to mailout_tag;
alter table public.mailout rename column dispatch_variables      to mailout_variables;
alter table public.mailout rename column dispatch_subject        to mailout_subject;
alter table public.mailout rename column dispatch_html           to mailout_html;
alter table public.mailout rename column dispatch_text           to mailout_text;
alter table public.mailout rename column dispatch_send_at        to mailout_send_at;
alter table public.mailout rename column dispatch_state          to mailout_state;
alter table public.mailout rename column dispatch_delivery_count to mailout_delivery_count;
alter table public.mailout rename column dispatch_created_at     to mailout_created_at;
alter table public.mailout rename column dispatch_sealed_at      to mailout_sealed_at;
alter table public.mailout rename column dispatch_completed_at   to mailout_completed_at;
alter table public.mailout rename column dispatch_held_at        to mailout_held_at;
alter table public.mailout rename column dispatch_held_by        to mailout_held_by;
alter table public.mailout rename column dispatch_cancelled_at   to mailout_cancelled_at;
alter table public.mailout rename column dispatch_cancelled_by   to mailout_cancelled_by;
alter table public.mailout rename column dispatch_swept_at       to mailout_swept_at;
alter table public.mailout rename column dispatch_priority       to mailout_priority;

alter table public.mailout_attachment rename column dispatch_attachment_id           to mailout_attachment_id;
alter table public.mailout_attachment rename column dispatch_id                      to mailout_id;
alter table public.mailout_attachment rename column dispatch_attachment_name         to mailout_attachment_name;
alter table public.mailout_attachment rename column dispatch_attachment_disposition  to mailout_attachment_disposition;
alter table public.mailout_attachment rename column dispatch_attachment_content_id   to mailout_attachment_content_id;
alter table public.mailout_attachment rename column dispatch_attachment_content_type to mailout_attachment_content_type;
alter table public.mailout_attachment rename column dispatch_attachment_size         to mailout_attachment_size;
alter table public.mailout_attachment rename column dispatch_attachment_sha256       to mailout_attachment_sha256;
alter table public.mailout_attachment rename column dispatch_attachment_created_at   to mailout_attachment_created_at;

alter table public.app rename constraint ck_client_handle to ck_app_handle;
alter table public.app_always_deliver rename constraint ck_client_always_deliver_tag to ck_app_always_deliver_tag;
alter table public.app_domain rename constraint ck_client_domain_name to ck_app_domain_name;
alter table public.app_key rename constraint ck_client_key_hash to ck_app_key_hash;
alter table public.app_key rename constraint ck_client_key_prefix to ck_app_key_prefix;
alter table public.mailout rename constraint ck_dispatch_delivery_count to ck_mailout_delivery_count;
alter table public.mailout rename constraint ck_dispatch_request_hash to ck_mailout_request_hash;
alter table public.mailout rename constraint ck_dispatch_state to ck_mailout_state;
alter table public.mailout_attachment rename constraint ck_dispatch_attachment_content_id to ck_mailout_attachment_content_id;
alter table public.mailout_attachment rename constraint ck_dispatch_attachment_disposition to ck_mailout_attachment_disposition;
alter table public.mailout_attachment rename constraint ck_dispatch_attachment_sha256 to ck_mailout_attachment_sha256;
alter table public.mailout_attachment rename constraint ck_dispatch_attachment_size to ck_mailout_attachment_size;
alter table public.app rename constraint pk_client to pk_app;
alter table public.app_always_deliver rename constraint pk_client_always_deliver to pk_app_always_deliver;
alter table public.app_domain rename constraint pk_client_domain to pk_app_domain;
alter table public.app_key rename constraint pk_client_key to pk_app_key;
alter table public.mailout rename constraint pk_dispatch to pk_mailout;
alter table public.mailout_attachment rename constraint pk_dispatch_attachment to pk_mailout_attachment;
alter table public.app rename constraint ux_client_handle to ux_app_handle;
alter table public.app_key rename constraint ux_client_key_prefix to ux_app_key_prefix;
alter table public.mailout_attachment rename constraint ux_dispatch_attachment_name to ux_mailout_attachment_name;
alter table public.app_always_deliver rename constraint fk_client_always_deliver_client to fk_app_always_deliver_app;
alter table public.app_domain rename constraint fk_client_domain_client to fk_app_domain_app;
alter table public.app_key rename constraint fk_client_key_client to fk_app_key_app;
alter table public.delivery rename constraint fk_delivery_dispatch to fk_delivery_mailout;
alter table public.mailout_attachment rename constraint fk_dispatch_attachment_dispatch to fk_mailout_attachment_mailout;
alter table public.mailout rename constraint fk_dispatch_client to fk_mailout_app;

alter index public.ix_client_key_client rename to ix_app_key_app;
alter index public.ix_delivery_dispatch rename to ix_delivery_mailout;
alter index public.ix_dispatch_created rename to ix_mailout_created;
alter index public.ix_dispatch_unswept rename to ix_mailout_unswept;
alter index public.ux_client_always_deliver_tag rename to ux_app_always_deliver_tag;
alter index public.ux_dispatch_attachment_content_id rename to ux_mailout_attachment_content_id;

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

-- What the tables say about themselves.

comment on table public.app is
    'An application allowed to hand mailouts to Clip. One row per calling application.';
comment on column public.app.app_is_enabled is
    'False refuses every request from the app without deleting its history.';
comment on table public.app_always_deliver is
    'A change made in the web app to the tags of an app''s mail that reach their recipient past the allow-list, one message to a mailout. Configuration''s Clip:Couriers:AlwaysDeliver rules are the defaults; no row means they stand.';
comment on column public.app_always_deliver.app_always_deliver_tag is
    'The tag the app puts on the mailout, as it was written when the change was made. Matched without regard to case.';
comment on column public.app_always_deliver.app_always_deliver_is_added is
    'True when the tag is added to the app''s rules. False when it is one of configuration''s, taken away from this app.';
comment on table public.app_domain is
    'The sending domains an app may use. One row per app and domain.';
comment on table public.app_key is
    'A credential an app presents as a bearer token. Several may be live for one app, so a key can be rotated without an outage.';
comment on table public.delivery is
    'One mailout''s message for one recipient, and what became of it.';
comment on column public.delivery.delivery_id is
    'The app''s own id for the recipient. No two deliveries share one, in a mailout or across mailouts, because the courier quotes it back as clip-delivery-id in every event.';
comment on column public.delivery.delivery_number is
    'Counts up as deliveries are stored, so a mailout''s recipients keep the order the app submitted them in. The id cannot do this, because it is the app''s own and carries no order. It is the cursor for paging and carries no other meaning.';
comment on column public.delivery.delivery_subject is
    'This recipient''s own subject. Null means the mailout''s. The same holds for html and text.';
comment on column public.delivery.delivery_is_past_allow_list is
    'True when the message reached a recipient who is not on the deployment''s allow-list, because Clip:Couriers:AlwaysDeliver names the app and tag of its mailout.';
comment on column public.delivery.delivery_reason_detail is
    'What the reason turned on. The allow-list entry for allowed-recipient, the tag for always-delivered and not-allowed, the number of messages in the mailout for not-alone.';
comment on column public.delivery_event.delivery_event_payload is
    'Everything the courier sent, as it arrived. Removed with the message bodies when the mailout is swept; the columns beside it stay.';
comment on table public.mailout is
    'One message going to many recipients, handed to Clip whole by an app.';
comment on column public.mailout.mailout_id is
    'The app''s own id for the mailout, for example the id of a mailout in the calling app. Submitting the same id again returns the existing mailout instead of creating a second one.';
comment on column public.mailout.mailout_request_hash is
    'SHA-256 of the submitted content in a fixed order. A repeat of the id with a different hash is a different mailout claiming the same id, and is refused.';
comment on column public.mailout.mailout_variables is
    'The app''s own name-value pairs, passed to the courier with every message and quoted back in every delivery event.';
comment on column public.mailout.mailout_send_at is
    'When the mailout is due. Null means as soon as possible.';
comment on column public.mailout.mailout_delivery_count is
    'How many deliveries the mailout holds, kept here so a listing does not count them.';
comment on column public.mailout.mailout_sealed_at is
    'When the app declared the mailout complete. Only a sealed mailout is ever sent.';
comment on column public.mailout.mailout_completed_at is
    'When the last delivery got an outcome and the mailout stopped needing a worker.';
comment on column public.mailout.mailout_held_at is
    'When the mailout was last put on hold. Kept after a release, as a record that it was held.';
comment on column public.mailout.mailout_held_by is
    'Who put it on hold: the app and key prefix, as handle/prefix.';
comment on column public.mailout.mailout_cancelled_at is
    'When the mailout was cancelled. A cancelled mailout is never sent again.';
comment on column public.mailout.mailout_cancelled_by is
    'Who cancelled it: the app and key prefix, as handle/prefix.';
comment on column public.mailout.mailout_swept_at is
    'When the bodies and files of this mailout were removed to save space. Null while it still has them. Statuses, subjects and courier message ids are never removed.';
comment on column public.mailout.mailout_priority is
    'What the X-Priority header of every message in this mailout says, as the app gave it. Null sends no such header.';
comment on table public.mailout_attachment is
    'A file sent with every message of a mailout. The bytes are on disk; this is the description.';
