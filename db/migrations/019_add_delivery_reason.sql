-- Why a delivery was sent or shredded, and which of its copies were left out.
--
-- A test environment decides for each message whether its mail really leaves: by the courier in
-- force, by Clip:Couriers:AllowedRecipients, or by Clip:Couriers:AlwaysDeliver. Whoever asks
-- why one message arrived and another did not is answered from what was recorded when Clip
-- decided. The settings cannot answer it, because they may have changed since.
--
-- delivery_is_past_allow_list says one of these reasons on its own. It is still written, so
-- the version before this one can run on this schema, and nothing here reads it any longer.
-- The rows it marks are the only older ones whose reason is known.

alter table public.delivery
    add column delivery_reason          varchar(30),
    add column delivery_reason_detail   text,
    add column delivery_removed_copies  text[] not null default '{}';

update public.delivery v
set delivery_reason = 'always-delivered',
    delivery_reason_detail = d.dispatch_tag
from public.dispatch d
where d.dispatch_id = v.dispatch_id
  and v.delivery_is_past_allow_list;

comment on column public.delivery.delivery_reason is
    'Why the message was sent or shredded: allowed-recipient, always-delivered, not-allowed, '
        'not-alone or shredder. Null where every message is sent, before the message is handed '
        'over, and for a delivery older than this column.';

comment on column public.delivery.delivery_reason_detail is
    'What the reason turned on. The allow-list entry for allowed-recipient, the tag for '
        'always-delivered and not-allowed, the number of messages in the dispatch for not-alone.';

comment on column public.delivery.delivery_removed_copies is
    'The cc and bcc addresses left out of a message that was sent, because the allow-list does '
        'not hold them.';
