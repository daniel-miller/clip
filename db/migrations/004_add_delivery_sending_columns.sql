-- What the worker needs to feed deliveries to a courier a few at a time, and to survive being
-- stopped halfway.
--
-- A worker claims a delivery by moving it from pending to sending and writing down who took it
-- and when. The claim is a lease, not a lock: if the worker dies, nothing is held, and once the
-- lease is older than the limit another worker returns the delivery to pending. That makes
-- sending at-least-once. A worker that dies after the courier accepted a message and before it
-- recorded the fact leaves a delivery that will be sent again; the window is one message wide,
-- and it is the price of never losing one.
--
-- delivery_attempt_count is also what tells one claim of a delivery from the next. A worker
-- records an outcome only if the count is still the one it claimed with, so a worker that was
-- presumed dead and comes back cannot overwrite what its replacement did.

alter table public.delivery
    add column delivery_next_attempt_at     timestamptz   not null default now(),
    add column delivery_attempt_count       integer       not null default 0,
    add column delivery_claimed_at          timestamptz,
    add column delivery_claimed_by          varchar(100),
    add column delivery_courier             varchar(20),
    add column delivery_courier_message_id  varchar(300),
    add column delivery_error               text,
    add column delivery_sent_at             timestamptz;

alter table public.dispatch
    add column dispatch_completed_at  timestamptz;

-- The worker's two questions, each answered from an index that holds only the rows that can
-- match: which pending deliveries are due, and which claims have gone stale. Both stay small
-- however many delivered rows pile up behind them.
create index ix_delivery_due on public.delivery (delivery_next_attempt_at, delivery_number)
    where delivery_status = 'pending';

create index ix_delivery_claimed on public.delivery (delivery_claimed_at)
    where delivery_status = 'sending';

comment on column public.delivery.delivery_next_attempt_at is
    'The earliest the delivery may be sent. Now when it is created; pushed into the future each '
        'time the courier asks to be tried later.';
comment on column public.delivery.delivery_attempt_count is
    'How many times a worker has claimed the delivery. It also identifies the claim: an outcome '
        'is recorded only by the worker whose claim is still the current one.';
comment on column public.delivery.delivery_claimed_at is
    'When the current claim was made. Null unless the status is sending.';
comment on column public.delivery.delivery_claimed_by is
    'The worker holding the claim, as machine, process and instance. For reading a log, not for '
        'deciding anything.';
comment on column public.delivery.delivery_courier is
    'The courier that carried the delivery: mailgun or shredder.';
comment on column public.delivery.delivery_courier_message_id is
    'The courier''s own identifier for the message, which its delivery events quote back.';
comment on column public.delivery.delivery_error is
    'What the courier said when it last refused or could not be reached. Kept across a retry, '
        'and cleared when the courier accepts the message.';
comment on column public.delivery.delivery_sent_at is
    'When the courier accepted the message.';
comment on column public.delivery.delivery_status is
    'pending: waiting to be sent, or waiting to be tried again. sending: claimed by a worker. '
        'queued: the courier accepted it. delivered: the courier reports it arrived. failed: it '
        'did not arrive, either by the courier''s report or because Clip gave up retrying. '
        'rejected: the courier refused the message itself. cancelled: stopped before it was sent. '
        'shredded: accepted by a courier that does not send.';
comment on column public.dispatch.dispatch_completed_at is
    'When the last delivery got an outcome and the dispatch stopped needing a worker.';
