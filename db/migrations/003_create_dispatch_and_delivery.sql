-- A dispatch is one message going to many people: a mailout, a run of notices. A
-- delivery is that message for one of them. The client hands Clip the whole dispatch at once and
-- Clip holds it, so that it can be fed to the courier a little at a time, cancelled before it is
-- due, and reported on recipient by recipient.
--
-- dispatch_key is the client's own name for the dispatch (a mailout's own id, say), and
-- with dispatch_request_hash it is what makes submitting safe to retry: the same key with the same
-- content returns the dispatch that already exists, and the same key with different content is
-- refused. Without it a request that timed out and was sent again would mail everyone twice.
--
-- The message's wording lives in two places on purpose. The dispatch carries the wording everyone
-- shares; a delivery carries its own only when that recipient's differs, and null means "the
-- dispatch's". A 20,000-recipient mailout with one body stores the body once.

create table public.dispatch (
    dispatch_id               uuid          not null default gen_random_uuid(),
    client_id                 uuid          not null,
    dispatch_key              varchar(100)  not null,
    dispatch_request_hash     bytea         not null,
    dispatch_label            varchar(200),

    dispatch_domain           varchar(253)  not null,
    dispatch_from_name        varchar(200),
    dispatch_from_address     varchar(254)  not null,
    dispatch_reply_to         varchar(254),
    dispatch_sender_address   varchar(254),

    dispatch_tag              varchar(128),
    dispatch_variables        jsonb         not null default '{}',

    dispatch_subject          varchar(998),
    dispatch_html             text,
    dispatch_text             text,

    dispatch_send_at          timestamptz,
    dispatch_state            varchar(20)   not null,
    dispatch_delivery_count   integer       not null,
    dispatch_created_at       timestamptz   not null default now(),
    dispatch_sealed_at        timestamptz,

    constraint pk_dispatch primary key (dispatch_id),
    constraint ux_dispatch_client_key unique (client_id, dispatch_key),
    constraint fk_dispatch_client foreign key (client_id)
        references public.client (client_id),
    constraint ck_dispatch_request_hash check (octet_length(dispatch_request_hash) = 32),
    constraint ck_dispatch_state check (
        dispatch_state in ('open', 'ready', 'held', 'completed', 'cancelled')),
    constraint ck_dispatch_delivery_count check (dispatch_delivery_count >= 0)
);

comment on table public.dispatch is
    'One message going to many recipients, handed to Clip whole by a client.';
comment on column public.dispatch.dispatch_key is
    'The client''s own identifier for the dispatch, unique per client. Submitting the same key '
        'again returns the existing dispatch instead of creating a second one.';
comment on column public.dispatch.dispatch_request_hash is
    'SHA-256 of the submitted content in a fixed order. A repeat of the key with a different hash '
        'is a different dispatch claiming the same name, and is refused.';
comment on column public.dispatch.dispatch_label is
    'What a person would call it, for example the mailout''s name. Shown to operators; never sent.';
comment on column public.dispatch.dispatch_domain is
    'The sending domain, which decides whose courier credentials carry the mail.';
comment on column public.dispatch.dispatch_sender_address is
    'The Sender header, when the mailbox that sends differs from the author in From.';
comment on column public.dispatch.dispatch_variables is
    'The client''s own name-value pairs, passed to the courier with every message and quoted back '
        'in every delivery event.';
comment on column public.dispatch.dispatch_subject is
    'The subject every delivery uses unless it carries its own. The same holds for html and text.';
comment on column public.dispatch.dispatch_send_at is
    'When the dispatch is due. Null means as soon as possible.';
comment on column public.dispatch.dispatch_state is
    'open: still being filled, never sent. ready: sealed and waiting or sending. held: paused by '
        'an operator. completed: every delivery has an outcome. cancelled: stopped; deliveries not '
        'yet sent never will be.';
comment on column public.dispatch.dispatch_delivery_count is
    'How many deliveries the dispatch holds, kept here so a listing does not count them.';
comment on column public.dispatch.dispatch_sealed_at is
    'When the client declared the dispatch complete. Only a sealed dispatch is ever sent.';

create table public.delivery (
    delivery_id          uuid          not null default gen_random_uuid(),
    delivery_number      bigint        generated always as identity,
    dispatch_id          uuid          not null,
    delivery_key         varchar(100)  not null,

    delivery_address     varchar(254)  not null,
    delivery_name        varchar(200),
    delivery_cc          text[]        not null default '{}',
    delivery_bcc         text[]        not null default '{}',

    delivery_subject     varchar(998),
    delivery_html        text,
    delivery_text        text,

    delivery_status      varchar(20)   not null default 'pending',
    delivery_created_at  timestamptz   not null default now(),
    delivery_updated_at  timestamptz   not null default now(),

    constraint pk_delivery primary key (delivery_id),
    constraint ux_delivery_number unique (delivery_number),
    constraint ux_delivery_dispatch_key unique (dispatch_id, delivery_key),
    constraint fk_delivery_dispatch foreign key (dispatch_id)
        references public.dispatch (dispatch_id),
    constraint ck_delivery_status check (
        delivery_status in (
            'pending', 'sending', 'queued', 'delivered', 'failed', 'rejected', 'cancelled',
            'shredded'))
);

-- Reading a dispatch's deliveries a page at a time, in the order they were submitted.
create index ix_delivery_dispatch on public.delivery (dispatch_id, delivery_number);

comment on table public.delivery is
    'One dispatch''s message for one recipient, and what became of it.';
comment on column public.delivery.delivery_number is
    'Counts up as deliveries are stored, so a dispatch''s recipients keep the order the client '
        'submitted them in. The id cannot do this: ids made in the same millisecond do not sort. '
        'It is the cursor for paging and carries no other meaning.';
comment on column public.delivery.delivery_key is
    'The client''s own identifier for the recipient within the dispatch, such as its own '
        'recipient id. It is how the client asks about, or cancels, one recipient.';
comment on column public.delivery.delivery_name is
    'The recipient''s display name for the To header. Null sends the bare address.';
comment on column public.delivery.delivery_subject is
    'This recipient''s own subject. Null means the dispatch''s. The same holds for html and text.';
comment on column public.delivery.delivery_status is
    'pending: waiting to be sent. sending: claimed by a worker. queued: the courier accepted it. '
        'delivered and failed: the courier''s final word. rejected: the courier refused it. '
        'cancelled: stopped before it was sent. shredded: accepted by a courier that does not send.';
