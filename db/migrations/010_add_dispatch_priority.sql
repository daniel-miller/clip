-- The priority a client asks its mail to carry.
--
-- An expiry notice, for example, can go out marked High, and a mail client shows that from the
-- X-Priority header. A client that says nothing gets no header.

alter table public.dispatch
    add column dispatch_priority  varchar(20);

comment on column public.dispatch.dispatch_priority is
    'What the X-Priority header of every message in this dispatch says, as the client gave it. '
        'Null sends no such header.';
