-- What the sender attached to a message, and what it was sent with.
--
-- An application can attach variables of its own to a message, and the courier returns them
-- on every event about it: which of the application's environments or queues sent it, for
-- one. The courier also names the key or login the message was sent with. Both were only
-- inside the payload, which is removed with the message bodies, so mail an application sent
-- without Clip could not be told apart by where in the application it came from.
--
-- The rows already here are filled from the payloads still kept.

alter table public.delivery_event
    add column delivery_event_variables   jsonb,
    add column delivery_event_credential  varchar(254);

update public.delivery_event
set delivery_event_variables = case
        when jsonb_typeof(delivery_event_payload #> '{event-data,user-variables}') = 'object'
         and length((delivery_event_payload #> '{event-data,user-variables}')::text) <= 4000
        then delivery_event_payload #> '{event-data,user-variables}'
    end,
    delivery_event_credential =
        left(nullif(btrim(delivery_event_payload #>> '{event-data,api-key-id}'), ''), 254)
where delivery_event_payload is not null;

comment on column public.delivery_event.delivery_event_variables is
    'The variables the sender attached to the message, as the courier returned them. Null '
        'when there were none, they were too large to keep, or the payload was gone first.';

comment on column public.delivery_event.delivery_event_credential is
    'The courier''s name for what the message was sent with: the id of an API key or an SMTP '
        'login. Never a secret. Null when the courier named none.';