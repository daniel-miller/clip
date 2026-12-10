-- Whether a message reached a recipient who is not on the allow-list.
--
-- A test environment that lists who it may reach can still deliver one client's tagged mail,
-- such as a password reset, to anybody: Clip:Couriers:AlwaysDeliver. A delivery sent that way
-- says so, and a tester who sees a real person's mail delivered can tell why it was not
-- shredded.

alter table public.delivery
    add column delivery_past_allow_list  boolean not null default false;

comment on column public.delivery.delivery_past_allow_list is
    'True when the message reached a recipient who is not on the deployment''s allow-list, '
        'because Clip:Couriers:AlwaysDeliver names the client and tag of its dispatch.';
