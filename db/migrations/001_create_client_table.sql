-- A client is an application allowed to hand dispatches to Clip, such as a web app sending its
-- mailouts or a service sending notices. Everything Clip stores hangs off one, so that a client
-- only ever sees its own mail and an operator can switch one off without touching the others.
--
-- The handle is the name people and configuration use ("mailer", "notices"); the id is what other
-- tables reference. The keys a client authenticates with, and the sending domains it may use,
-- arrive in their own tables with the code that reads them.

create table public.client (
    client_id          uuid         not null default gen_random_uuid(),
    client_handle      varchar(50)  not null,
    client_name        varchar(100) not null,
    client_is_enabled  boolean      not null default true,
    client_created_at  timestamptz  not null default now(),

    constraint pk_client primary key (client_id),
    constraint ux_client_handle unique (client_handle),
    constraint ck_client_handle check (client_handle ~ '^[a-z][a-z0-9-]*$')
);

comment on table public.client is
    'An application allowed to hand dispatches to Clip. One row per calling application.';
comment on column public.client.client_handle is
    'The name used in configuration, key prefixes and the operator UI. Lowercase letters, digits '
        'and hyphens.';
comment on column public.client.client_is_enabled is
    'False refuses every request from the client without deleting its history.';
