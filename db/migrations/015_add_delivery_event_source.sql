-- Where a courier's event came from: its account and its sending domain.
--
-- One deployment can take events from more than one Mailgun account, each signing with its
-- own key, and an account-level webhook reports every domain in the account, including mail
-- Clip did not send. Both facts were only inside the payload, which is removed with the
-- message bodies, so an event could not be listed or searched by its source.
--
-- The rows already here are filled from the payloads still kept. A row whose payload has
-- been removed stays without a source.

alter table public.delivery_event
    add column delivery_event_account  varchar(100),
    add column delivery_event_domain   varchar(253);

update public.delivery_event
set delivery_event_account = left(delivery_event_payload #>> '{event-data,account,id}', 100),
    delivery_event_domain  = left(lower(delivery_event_payload #>> '{event-data,domain,name}'), 253)
where delivery_event_payload is not null;

comment on column public.delivery_event.delivery_event_account is
    'The courier''s identifier for the account the event came from. Null when the courier '
        'named none, or the event was stored before this column and its payload is gone.';

comment on column public.delivery_event.delivery_event_domain is
    'The sending domain the event is about, in lower case. Null when the courier named none, '
        'or the event was stored before this column and its payload is gone.';
