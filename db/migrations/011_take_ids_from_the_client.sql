-- The client names each dispatch and each delivery with its own id, and Clip keeps that id as
-- the row's primary key.
--
-- Until now each row had two identifiers: the id Clip gave it, and a key the client chose. A
-- delivery's key and its id were easy to mistake for each other, and every client had to keep a
-- second identifier only to talk to Clip. So the keys are removed.
--
-- Rows already stored keep the ids Clip gave them. A client can no longer find those rows under
-- its own identifier, so a dispatch that is still waiting should finish, or be cancelled, before
-- this runs.

alter table public.dispatch
    drop constraint ux_dispatch_client_key,
    drop column dispatch_key,
    alter column dispatch_id drop default;

alter table public.delivery
    drop constraint ux_delivery_dispatch_key,
    drop column delivery_key,
    alter column delivery_id drop default;

comment on column public.dispatch.dispatch_id is
    'The client''s own id for the dispatch, for example the id of a mailout in the calling app. '
        'Submitting the same id again returns the existing dispatch instead of creating a second one.';
comment on column public.dispatch.dispatch_request_hash is
    'SHA-256 of the submitted content in a fixed order. A repeat of the id with a different hash '
        'is a different dispatch claiming the same id, and is refused.';
comment on column public.delivery.delivery_id is
    'The client''s own id for the recipient. No two deliveries share one, in a dispatch or across '
        'dispatches, because the courier quotes it back as clip-delivery-id in every event.';
comment on column public.delivery.delivery_number is
    'Counts up as deliveries are stored, so a dispatch''s recipients keep the order the client '
        'submitted them in. The id cannot do this, because it is the client''s own and carries no '
        'order. It is the cursor for paging and carries no other meaning.';
