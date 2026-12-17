-- Until now a delivery stopped at queued. The courier accepted the message and nothing ever
-- reported what became of it, so delivered existed in the list of statuses and was never
-- written, and failed only ever meant that Clip itself gave up.
--
-- Mailgun does report back, over webhooks, and every message already leaves carrying
-- v:clip-delivery-id for exactly this. This table is where the reports are kept.
--
-- Why the events are kept and not folded straight into the delivery row:
--
--   A delivery that reads failed is worth little without the reason, the code and the time,
--   and a conversation about one message is mostly questions this table answers.
--
--   Events arrive more than once. Mailgun retries until it gets a 2xx, and the token an event
--   is signed with is unique to it, so the unique index below is both the replay defence and
--   the idempotency key.
--
--   Some events are about messages this database has never heard of: a test send from the
--   Mailgun console, or another environment's mail reported to this address. Those are stored
--   with no delivery and not dropped.
--
-- Not every event moves the delivery. A temporary failure leaves it queued, because Mailgun is
-- still trying. Opens, clicks and complaints are recorded and change nothing. An event about a
-- cc or bcc address is recorded against the delivery and does not settle it: the delivery's
-- status is what happened to the recipient it is addressed to.

create table public.delivery_event (
    delivery_event_id         uuid          not null default gen_random_uuid(),
    delivery_id               uuid,
    event_courier             varchar(20)   not null,
    event_type                varchar(40)   not null,
    event_severity            varchar(20),
    event_courier_message_id  varchar(300),
    event_recipient           varchar(254),
    event_reason              text,
    event_code                varchar(20),
    event_occurred_at         timestamptz   not null,
    event_received_at         timestamptz   not null default now(),
    event_token               varchar(100)  not null,
    event_payload             jsonb,

    constraint pk_delivery_event primary key (delivery_event_id),
    constraint ux_delivery_event_token unique (event_courier, event_token),
    constraint fk_delivery_event_delivery foreign key (delivery_id)
        references public.delivery (delivery_id)
);

create index ix_delivery_event_delivery
    on public.delivery_event (delivery_id, event_occurred_at desc);

-- Finding the events nothing matched, to remove them when they are old.
create index ix_delivery_event_unmatched
    on public.delivery_event (event_received_at)
    where delivery_id is null;

-- An event that does not carry Clip's own variable finds its delivery by the message id.
create index ix_delivery_courier_message
    on public.delivery (delivery_courier_message_id)
    where delivery_courier_message_id is not null;

alter table public.delivery
    add column delivery_settled_at  timestamptz;

comment on table public.delivery_event is
    'What a courier reported about a message after accepting it. One row per event, kept '
        'whether or not it matched a delivery.';
comment on column public.delivery_event.delivery_id is
    'The delivery the event is about. Null when nothing here matched it, which is normal for a '
        'test send from the courier''s console and for another environment''s mail.';
comment on column public.delivery_event.event_courier is
    'The courier that reported it: mailgun.';
comment on column public.delivery_event.event_type is
    'What happened, in the courier''s own words: delivered, failed, rejected, complained, '
        'opened, clicked. Only the first three can change a delivery.';
comment on column public.delivery_event.event_severity is
    'How final a failure is. Permanent means the address will never accept it; temporary means '
        'the courier is still trying, and the delivery stays queued.';
comment on column public.delivery_event.event_courier_message_id is
    'The courier''s identifier for the message, without the angle brackets it is sent in.';
comment on column public.delivery_event.event_recipient is
    'The address the event is about. It settles the delivery only when it is the address the '
        'delivery is to, and not one of its copies.';
comment on column public.delivery_event.event_reason is
    'Why, when the courier says why: the receiving mail server''s own words where it gave any.';
comment on column public.delivery_event.event_code is
    'The SMTP or courier code behind the reason, where one was given.';
comment on column public.delivery_event.event_occurred_at is
    'When the courier says it happened. Events arrive out of order, so this orders them.';
comment on column public.delivery_event.event_received_at is
    'When Clip received it.';
comment on column public.delivery_event.event_token is
    'The single-use token the courier signed the event with. Unique per courier, so an event '
        'sent twice is stored once.';
comment on column public.delivery_event.event_payload is
    'Everything the courier sent, as it arrived. Removed with the message bodies when the '
        'dispatch is swept; the columns beside it stay.';
comment on column public.delivery.delivery_settled_at is
    'When the courier says the message was delivered, or finally was not. Null until it '
        'reports, and for a delivery that never reached the courier.';
