-- Two column comments gave one client's own product as their example. Clip's comments describe
-- Clip, so they now give an example any client could have. Nothing else changes.

comment on column public.client_domain.client_domain_name is
    'The domain as Mailgun knows it, lowercase, for example mg.example.org.';

comment on column public.dispatch.dispatch_id is
    'The client''s own id for the dispatch, for example the id of a mailout in the calling app. '
        'Submitting the same id again returns the existing dispatch instead of creating a second one.';
