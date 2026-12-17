-- How a client proves who it is, and which sending domains it may use.
--
-- A key looks like clip_<environment>_<prefix>_<secret>. The prefix is stored in the clear and
-- is how the row is found; the secret is 32 random bytes and only its SHA-256 is kept, so a copy
-- of this table cannot be turned back into working keys. A fast hash is enough here because the
-- secret is random and full length, with nothing to guess - the slow hashes exist for passwords
-- people choose.
--
-- A client may hold several keys at once. That is how a key is rotated without an outage: issue
-- the new one, move the caller over, then revoke the old one. Revoking sets a date and keeps the
-- row, so the history of which key was live when survives.

create table public.client_key (
    client_key_id            uuid         not null default gen_random_uuid(),
    client_id                uuid         not null,
    client_key_prefix        varchar(12)  not null,
    client_key_hash          bytea        not null,
    client_key_label         varchar(100),
    client_key_created_at    timestamptz  not null default now(),
    client_key_last_used_at  timestamptz,
    client_key_revoked_at    timestamptz,

    constraint pk_client_key primary key (client_key_id),
    constraint ux_client_key_prefix unique (client_key_prefix),
    constraint fk_client_key_client foreign key (client_id)
        references public.client (client_id),
    constraint ck_client_key_prefix check (client_key_prefix ~ '^[0-9a-f]{12}$'),
    constraint ck_client_key_hash check (octet_length(client_key_hash) = 32)
);

create index ix_client_key_client on public.client_key (client_id);

comment on table public.client_key is
    'A credential a client presents as a bearer token. Several may be live for one client, so a '
        'key can be rotated without an outage.';
comment on column public.client_key.client_key_prefix is
    'The public part of the key, 12 hex characters. Safe to show in logs and the operator UI; '
        'it identifies the key without being able to authenticate as it.';
comment on column public.client_key.client_key_hash is
    'SHA-256 of the secret part. The secret itself is shown once, when the key is issued, and '
        'is stored nowhere.';
comment on column public.client_key.client_key_label is
    'What the key is for, in the issuer''s words: the server or deployment that holds it.';
comment on column public.client_key.client_key_last_used_at is
    'Refreshed at most once a minute, so it says whether a key is still in use without a write '
        'on every request.';
comment on column public.client_key.client_key_revoked_at is
    'Set when the key is revoked. A revoked key is refused and never reinstated.';

-- The Mailgun sending domains a client may name as the sender of a dispatch. Without a row here
-- a client cannot send from a domain even when Clip holds that domain's Mailgun credentials, so
-- one application cannot send as another's domain.

create table public.client_domain (
    client_id                 uuid          not null,
    client_domain_name        varchar(253)  not null,
    client_domain_created_at  timestamptz   not null default now(),

    constraint pk_client_domain primary key (client_id, client_domain_name),
    constraint fk_client_domain_client foreign key (client_id)
        references public.client (client_id),
    constraint ck_client_domain_name check (
        client_domain_name = lower(client_domain_name) and client_domain_name ~ '^[a-z0-9.-]+$')
);

comment on table public.client_domain is
    'The sending domains a client may use. One row per client and domain.';
comment on column public.client_domain.client_domain_name is
    'The domain as Mailgun knows it, lowercase, for example mg.example.org.';
