-- Files that travel with every message of a dispatch: attachments the recipient can open, and
-- inline images the html refers to.
--
-- A file is uploaded once per dispatch and sent with each delivery. Before Clip, one client fetched
-- every image in a message again for every recipient, so a 20,000-recipient mailout downloaded
-- its logo 20,000 times inside the web request.
--
-- The bytes are kept on disk, under the folder named in Clip:Attachments:Path, at
-- <dispatch id>/<sha-256>. This table holds what is needed to find the file and to describe it
-- to the courier. Keeping the bytes out of the database keeps them out of every backup and
-- every query plan; the hash is what proves the file on disk is the one that was uploaded.

create table public.dispatch_attachment (
    attachment_id            uuid          not null default gen_random_uuid(),
    dispatch_id              uuid          not null,
    attachment_name          varchar(255)  not null,
    attachment_disposition   varchar(10)   not null,
    attachment_content_id    varchar(200),
    attachment_content_type  varchar(255)  not null,
    attachment_size          bigint        not null,
    attachment_sha256        bytea         not null,
    attachment_created_at    timestamptz   not null default now(),

    constraint pk_dispatch_attachment primary key (attachment_id),
    constraint fk_dispatch_attachment_dispatch foreign key (dispatch_id)
        references public.dispatch (dispatch_id),
    constraint ux_dispatch_attachment_name unique (dispatch_id, attachment_disposition, attachment_name),
    constraint ck_dispatch_attachment_disposition check (
        attachment_disposition in ('attachment', 'inline')),
    constraint ck_dispatch_attachment_content_id check (
        (attachment_disposition = 'inline') = (attachment_content_id is not null)),
    constraint ck_dispatch_attachment_sha256 check (octet_length(attachment_sha256) = 32),
    constraint ck_dispatch_attachment_size check (attachment_size >= 0)
);

-- The html finds an inline image by its content id, so two images cannot share one.
create unique index ux_dispatch_attachment_content_id
    on public.dispatch_attachment (dispatch_id, attachment_content_id)
    where attachment_content_id is not null;

comment on table public.dispatch_attachment is
    'A file sent with every message of a dispatch. The bytes are on disk; this is the description.';
comment on column public.dispatch_attachment.attachment_name is
    'The file name the recipient sees.';
comment on column public.dispatch_attachment.attachment_disposition is
    'attachment: a file the recipient can open or save. inline: an image shown inside the html.';
comment on column public.dispatch_attachment.attachment_content_id is
    'For an inline image, the name the html refers to it by, as in <img src="cid:logo.png">. '
        'Null for an attachment.';
comment on column public.dispatch_attachment.attachment_sha256 is
    'SHA-256 of the bytes, which is also the name of the file on disk.';
