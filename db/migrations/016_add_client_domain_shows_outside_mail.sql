-- Whether a client's managers see mail on a sending domain that Clip did not send.
--
-- An account-level webhook reports every message on a domain, including mail an application
-- sent to the courier directly. Those events match no delivery, so they belong to no client,
-- and only an operator saw them. A domain used by one application alone is that application's
-- mail whoever sent it, and its managers have a reason to see all of it.
--
-- A grant lets a client send from a domain. It does not say the rest of the domain's mail is
-- that client's to read, so this is a separate fact, off unless an operator turns it on.

alter table public.client_domain
    add column client_domain_shows_outside_mail  boolean  not null  default false;

comment on column public.client_domain.client_domain_shows_outside_mail is
    'Whether the client''s managers see courier events on this domain that matched no '
        'delivery: mail the domain sent without this Clip. An operator sets it.';