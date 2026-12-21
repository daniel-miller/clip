-- A client's own changes to the mail that reaches its recipient past the allow-list.
--
-- Clip:Couriers:AlwaysDeliver names, for each client, the tags whose dispatches of one message
-- reach their recipient on an environment with an allow-list. Configuration is changed where the
-- deployment keeps it and read once at startup, so the people who know which of a client's mail
-- a real person asks for, its managers, had no way to change it. A row here is one change made
-- in the web app: a tag added to the client's rules, or one of configuration's taken away.
--
-- Configuration's rules are the defaults. What applies to a client is those, less the ones taken
-- away here, with the ones added here. Keeping the changes and not a whole list means a rule
-- added to configuration later still reaches a client someone has already changed. A row hangs
-- off the client's id, so it follows the client through a change of handle, which a rule in
-- configuration does not.
--
-- Tags are matched without regard to case, as configuration's are, so a client holds one row
-- for a tag however it is written.

create table public.client_always_deliver (
    client_id                         uuid          not null,
    client_always_deliver_tag         varchar(128)  not null,
    client_always_deliver_is_added    boolean       not null,
    client_always_deliver_changed_by  varchar(254)  not null,
    client_always_deliver_changed_at  timestamptz   not null,

    constraint pk_client_always_deliver primary key (client_id, client_always_deliver_tag),
    constraint fk_client_always_deliver_client foreign key (client_id)
        references public.client (client_id),
    constraint ck_client_always_deliver_tag check (
        client_always_deliver_tag = btrim(client_always_deliver_tag)
        and client_always_deliver_tag <> '')
);

create unique index ux_client_always_deliver_tag
    on public.client_always_deliver (client_id, lower(client_always_deliver_tag));

comment on table public.client_always_deliver is
    'A change made in the web app to the tags of a client''s mail that reach their recipient '
        'past the allow-list, one message to a dispatch. Configuration''s '
        'Clip:Couriers:AlwaysDeliver rules are the defaults; no row means they stand.';
comment on column public.client_always_deliver.client_always_deliver_tag is
    'The tag the client puts on the dispatch, as it was written when the change was made. '
        'Matched without regard to case.';
comment on column public.client_always_deliver.client_always_deliver_is_added is
    'True when the tag is added to the client''s rules. False when it is one of '
        'configuration''s, taken away from this client.';
comment on column public.client_always_deliver.client_always_deliver_changed_by is
    'Who made the change, as operator/address.';
