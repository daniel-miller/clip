-- A value an operator chose in the web app, standing in for one configuration holds.
--
-- Configuration is read once, at startup, and changed where the deployment keeps it. A few
-- settings are better changed while the API runs: the courier, for one, so an operator can
-- stop mail leaving an environment without editing its files and restarting it. The value
-- is kept here and not in the API's memory, so it survives a restart and every instance on
-- the database reads the same one.
--
-- Each setting decides for itself what may stand in for its configured value. The courier
-- takes only one that reaches no more people than configuration's does, so this table can
-- stop mail but never start it.

create table public.setting_override (
    setting_override_key         varchar(200)  not null,
    setting_override_value       varchar(1000) not null,
    setting_override_changed_by  varchar(254)  not null,
    setting_override_changed_at  timestamptz   not null,

    constraint pk_setting_override primary key (setting_override_key)
);

comment on table public.setting_override is
    'A value chosen in the web app in place of the one configuration holds. One row per '
        'setting that has one; no row means configuration''s value is in force.';
comment on column public.setting_override.setting_override_key is
    'The setting''s full name, its sections joined by colons, for example Clip:Couriers:Active.';
comment on column public.setting_override.setting_override_value is
    'The value in force in place of configuration''s.';
comment on column public.setting_override.setting_override_changed_by is
    'Who chose it, as operator/address.';
