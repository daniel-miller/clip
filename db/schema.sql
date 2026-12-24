--
-- PostgreSQL database dump
--


-- Dumped from database version 18.6
-- Dumped by pg_dump version 18.6

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: clip_work; Type: DATABASE; Schema: -; Owner: -
--

CREATE DATABASE clip_work WITH TEMPLATE = template0 ENCODING = 'UTF8' LOCALE_PROVIDER = libc LOCALE = 'English_Canada.1252';


\connect clip_work

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

SET default_table_access_method = heap;

--
-- Name: app; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.app (
    app_id uuid DEFAULT gen_random_uuid() NOT NULL,
    app_handle character varying(100) NOT NULL,
    app_name character varying(100) NOT NULL,
    app_is_enabled boolean DEFAULT true NOT NULL,
    app_created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_app_handle CHECK (((app_handle)::text ~ '^[a-z][a-z0-9-]*$'::text))
);


--
-- Name: TABLE app; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.app IS 'An application allowed to hand mailouts to Clip. One row per calling application.';


--
-- Name: COLUMN app.app_handle; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app.app_handle IS 'The name used in configuration, key prefixes and the operator UI. Lowercase letters, digits and hyphens.';


--
-- Name: COLUMN app.app_is_enabled; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app.app_is_enabled IS 'False refuses every request from the app without deleting its history.';


--
-- Name: app_always_deliver; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.app_always_deliver (
    app_id uuid NOT NULL,
    app_always_deliver_tag character varying(128) NOT NULL,
    app_always_deliver_is_added boolean NOT NULL,
    app_always_deliver_changed_by character varying(254) NOT NULL,
    app_always_deliver_changed_at timestamp with time zone NOT NULL,
    CONSTRAINT ck_app_always_deliver_tag CHECK ((((app_always_deliver_tag)::text = btrim((app_always_deliver_tag)::text)) AND ((app_always_deliver_tag)::text <> ''::text)))
);


--
-- Name: TABLE app_always_deliver; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.app_always_deliver IS 'A change made in the web app to the tags of an app''s mail that reach their recipient past the allow-list, one message to a mailout. Configuration''s Clip:Couriers:AlwaysDeliver rules are the defaults; no row means they stand.';


--
-- Name: COLUMN app_always_deliver.app_always_deliver_tag; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_always_deliver.app_always_deliver_tag IS 'The tag the app puts on the mailout, as it was written when the change was made. Matched without regard to case.';


--
-- Name: COLUMN app_always_deliver.app_always_deliver_is_added; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_always_deliver.app_always_deliver_is_added IS 'True when the tag is added to the app''s rules. False when it is one of configuration''s, taken away from this app.';


--
-- Name: COLUMN app_always_deliver.app_always_deliver_changed_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_always_deliver.app_always_deliver_changed_by IS 'Who made the change, as operator/address.';


--
-- Name: app_domain; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.app_domain (
    app_id uuid NOT NULL,
    app_domain_name character varying(253) NOT NULL,
    app_domain_created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_app_domain_name CHECK ((((app_domain_name)::text = lower((app_domain_name)::text)) AND ((app_domain_name)::text ~ '^[a-z0-9.-]+$'::text)))
);


--
-- Name: TABLE app_domain; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.app_domain IS 'The sending domains an app may use. One row per app and domain.';


--
-- Name: COLUMN app_domain.app_domain_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_domain.app_domain_name IS 'The domain as Mailgun knows it, lowercase, for example mg.example.org.';


--
-- Name: app_key; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.app_key (
    app_key_id uuid DEFAULT gen_random_uuid() NOT NULL,
    app_id uuid NOT NULL,
    app_key_prefix character varying(12) NOT NULL,
    app_key_hash bytea NOT NULL,
    app_key_label character varying(100),
    app_key_created_at timestamp with time zone DEFAULT now() NOT NULL,
    app_key_last_used_at timestamp with time zone,
    app_key_revoked_at timestamp with time zone,
    CONSTRAINT ck_app_key_hash CHECK ((octet_length(app_key_hash) = 32)),
    CONSTRAINT ck_app_key_prefix CHECK (((app_key_prefix)::text ~ '^[0-9a-f]{12}$'::text))
);


--
-- Name: TABLE app_key; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.app_key IS 'A credential an app presents as a bearer token. Several may be live for one app, so a key can be rotated without an outage.';


--
-- Name: COLUMN app_key.app_key_prefix; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_key.app_key_prefix IS 'The public part of the key, 12 hex characters. Safe to show in logs and the operator UI; it identifies the key without being able to authenticate as it.';


--
-- Name: COLUMN app_key.app_key_hash; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_key.app_key_hash IS 'SHA-256 of the secret part. The secret itself is shown once, when the key is issued, and is stored nowhere.';


--
-- Name: COLUMN app_key.app_key_label; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_key.app_key_label IS 'What the key is for, in the issuer''s words: the server or deployment that holds it.';


--
-- Name: COLUMN app_key.app_key_last_used_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_key.app_key_last_used_at IS 'Refreshed at most once a minute, so it says whether a key is still in use without a write on every request.';


--
-- Name: COLUMN app_key.app_key_revoked_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.app_key.app_key_revoked_at IS 'Set when the key is revoked. A revoked key is refused and never reinstated.';


--
-- Name: delivery; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.delivery (
    delivery_id uuid NOT NULL,
    delivery_number bigint NOT NULL,
    mailout_id uuid NOT NULL,
    delivery_address character varying(254) NOT NULL,
    delivery_name character varying(200),
    delivery_cc text[] DEFAULT '{}'::text[] NOT NULL,
    delivery_bcc text[] DEFAULT '{}'::text[] NOT NULL,
    delivery_subject character varying(998),
    delivery_html text,
    delivery_text text,
    delivery_status character varying(20) DEFAULT 'pending'::character varying NOT NULL,
    delivery_created_at timestamp with time zone DEFAULT now() NOT NULL,
    delivery_updated_at timestamp with time zone DEFAULT now() NOT NULL,
    delivery_next_attempt_at timestamp with time zone DEFAULT now() NOT NULL,
    delivery_attempt_count integer DEFAULT 0 NOT NULL,
    delivery_claimed_at timestamp with time zone,
    delivery_claimed_by character varying(100),
    delivery_courier character varying(20),
    delivery_courier_message_id character varying(300),
    delivery_error text,
    delivery_sent_at timestamp with time zone,
    delivery_settled_at timestamp with time zone,
    delivery_is_past_allow_list boolean DEFAULT false NOT NULL,
    delivery_reason character varying(30),
    delivery_reason_detail text,
    delivery_removed_copies text[] DEFAULT '{}'::text[] NOT NULL,
    CONSTRAINT ck_delivery_status CHECK (((delivery_status)::text = ANY ((ARRAY['pending'::character varying, 'sending'::character varying, 'queued'::character varying, 'delivered'::character varying, 'failed'::character varying, 'rejected'::character varying, 'cancelled'::character varying, 'shredded'::character varying])::text[])))
);


--
-- Name: TABLE delivery; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.delivery IS 'One mailout''s message for one recipient, and what became of it.';


--
-- Name: COLUMN delivery.delivery_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_id IS 'The app''s own id for the recipient. No two deliveries share one, in a mailout or across mailouts, because the courier quotes it back as clip-delivery-id in every event.';


--
-- Name: COLUMN delivery.delivery_number; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_number IS 'Counts up as deliveries are stored, so a mailout''s recipients keep the order the app submitted them in. The id cannot do this, because it is the app''s own and carries no order. It is the cursor for paging and carries no other meaning.';


--
-- Name: COLUMN delivery.delivery_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_name IS 'The recipient''s display name for the To header. Null sends the bare address.';


--
-- Name: COLUMN delivery.delivery_subject; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_subject IS 'This recipient''s own subject. Null means the mailout''s. The same holds for html and text.';


--
-- Name: COLUMN delivery.delivery_status; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_status IS 'pending: waiting to be sent, or waiting to be tried again. sending: claimed by a worker. queued: the courier accepted it. delivered: the courier reports it arrived. failed: it did not arrive, either by the courier''s report or because Clip gave up retrying. rejected: the courier refused the message itself. cancelled: stopped before it was sent. shredded: accepted by a courier that does not send.';


--
-- Name: COLUMN delivery.delivery_next_attempt_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_next_attempt_at IS 'The earliest the delivery may be sent. Now when it is created; pushed into the future each time the courier asks to be tried later.';


--
-- Name: COLUMN delivery.delivery_attempt_count; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_attempt_count IS 'How many times a worker has claimed the delivery. It also identifies the claim: an outcome is recorded only by the worker whose claim is still the current one.';


--
-- Name: COLUMN delivery.delivery_claimed_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_claimed_at IS 'When the current claim was made. Null unless the status is sending.';


--
-- Name: COLUMN delivery.delivery_claimed_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_claimed_by IS 'The worker holding the claim, as machine, process and instance. For reading a log, not for deciding anything.';


--
-- Name: COLUMN delivery.delivery_courier; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_courier IS 'The courier that carried the delivery: mailgun or shredder.';


--
-- Name: COLUMN delivery.delivery_courier_message_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_courier_message_id IS 'The courier''s own identifier for the message, which its delivery events quote back.';


--
-- Name: COLUMN delivery.delivery_error; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_error IS 'What the courier said when it last refused or could not be reached. Kept across a retry, and cleared when the courier accepts the message.';


--
-- Name: COLUMN delivery.delivery_sent_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_sent_at IS 'When the courier accepted the message.';


--
-- Name: COLUMN delivery.delivery_settled_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_settled_at IS 'When the courier says the message was delivered, or finally was not. Null until it reports, and for a delivery that never reached the courier.';


--
-- Name: COLUMN delivery.delivery_is_past_allow_list; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_is_past_allow_list IS 'True when the message reached a recipient who is not on the deployment''s allow-list, because Clip:Couriers:AlwaysDeliver names the app and tag of its mailout.';


--
-- Name: COLUMN delivery.delivery_reason; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_reason IS 'Why the message was sent or shredded: allowed-recipient, always-delivered, not-allowed, not-alone or shredder. Null where every message is sent, before the message is handed over, and for a delivery older than this column.';


--
-- Name: COLUMN delivery.delivery_reason_detail; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_reason_detail IS 'What the reason turned on. The allow-list entry for allowed-recipient, the tag for always-delivered and not-allowed, the number of messages in the mailout for not-alone.';


--
-- Name: COLUMN delivery.delivery_removed_copies; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_removed_copies IS 'The cc and bcc addresses left out of a message that was sent, because the allow-list does not hold them.';


--
-- Name: delivery_delivery_number_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.delivery ALTER COLUMN delivery_number ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.delivery_delivery_number_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: delivery_event; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.delivery_event (
    delivery_event_id uuid DEFAULT gen_random_uuid() NOT NULL,
    delivery_id uuid,
    delivery_event_courier character varying(20) NOT NULL,
    delivery_event_type character varying(40) NOT NULL,
    delivery_event_severity character varying(20),
    delivery_event_courier_message_id character varying(300),
    delivery_event_recipient character varying(254),
    delivery_event_reason text,
    delivery_event_code character varying(20),
    delivery_event_occurred_at timestamp with time zone NOT NULL,
    delivery_event_received_at timestamp with time zone DEFAULT now() NOT NULL,
    delivery_event_token character varying(100) NOT NULL,
    delivery_event_payload jsonb,
    delivery_event_domain character varying(253),
    delivery_event_variables jsonb,
    delivery_event_credential character varying(254)
);


--
-- Name: TABLE delivery_event; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.delivery_event IS 'What a courier reported about a message after accepting it. One row per event, kept whether or not it matched a delivery.';


--
-- Name: COLUMN delivery_event.delivery_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_id IS 'The delivery the event is about. Null when nothing here matched it, which is normal for a test send from the courier''s console and for another environment''s mail.';


--
-- Name: COLUMN delivery_event.delivery_event_courier; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_courier IS 'The courier that reported it: mailgun.';


--
-- Name: COLUMN delivery_event.delivery_event_type; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_type IS 'What happened, in the courier''s own words: delivered, failed, rejected, complained, opened, clicked. Only the first three can change a delivery.';


--
-- Name: COLUMN delivery_event.delivery_event_severity; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_severity IS 'How final a failure is. Permanent means the address will never accept it; temporary means the courier is still trying, and the delivery stays queued.';


--
-- Name: COLUMN delivery_event.delivery_event_courier_message_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_courier_message_id IS 'The courier''s identifier for the message, without the angle brackets it is sent in.';


--
-- Name: COLUMN delivery_event.delivery_event_recipient; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_recipient IS 'The address the event is about. It settles the delivery only when it is the address the delivery is to, and not one of its copies.';


--
-- Name: COLUMN delivery_event.delivery_event_reason; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_reason IS 'Why, when the courier says why: the receiving mail server''s own words where it gave any.';


--
-- Name: COLUMN delivery_event.delivery_event_code; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_code IS 'The SMTP or courier code behind the reason, where one was given.';


--
-- Name: COLUMN delivery_event.delivery_event_occurred_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_occurred_at IS 'When the courier says it happened. Events arrive out of order, so this orders them.';


--
-- Name: COLUMN delivery_event.delivery_event_received_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_received_at IS 'When Clip received it.';


--
-- Name: COLUMN delivery_event.delivery_event_token; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_token IS 'The single-use token the courier signed the event with. Unique per courier, so an event sent twice is stored once.';


--
-- Name: COLUMN delivery_event.delivery_event_payload; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_payload IS 'Everything the courier sent, as it arrived. Removed with the message bodies when the mailout is swept; the columns beside it stay.';


--
-- Name: COLUMN delivery_event.delivery_event_domain; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_domain IS 'The sending domain the event is about, in lower case. Null when the courier named none, or the event was stored before this column and its payload is gone.';


--
-- Name: COLUMN delivery_event.delivery_event_variables; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_variables IS 'The variables the sender attached to the message, as the courier returned them. Null when there were none, they were too large to keep, or the payload was gone first.';


--
-- Name: COLUMN delivery_event.delivery_event_credential; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_credential IS 'The courier''s name for what the message was sent with: the id of an API key or an SMTP login. Never a secret. Null when the courier named none.';


--
-- Name: mailout; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mailout (
    mailout_id uuid NOT NULL,
    app_id uuid NOT NULL,
    mailout_request_hash bytea NOT NULL,
    mailout_label character varying(200),
    mailout_domain character varying(253) NOT NULL,
    mailout_from_name character varying(200),
    mailout_from_address character varying(254) NOT NULL,
    mailout_reply_to character varying(254),
    mailout_sender_address character varying(254),
    mailout_tag character varying(128),
    mailout_variables jsonb DEFAULT '{}'::jsonb NOT NULL,
    mailout_subject character varying(998),
    mailout_html text,
    mailout_text text,
    mailout_send_at timestamp with time zone,
    mailout_state character varying(20) NOT NULL,
    mailout_delivery_count integer NOT NULL,
    mailout_created_at timestamp with time zone DEFAULT now() NOT NULL,
    mailout_sealed_at timestamp with time zone,
    mailout_completed_at timestamp with time zone,
    mailout_held_at timestamp with time zone,
    mailout_held_by character varying(254),
    mailout_cancelled_at timestamp with time zone,
    mailout_cancelled_by character varying(254),
    mailout_swept_at timestamp with time zone,
    mailout_priority character varying(20),
    CONSTRAINT ck_mailout_delivery_count CHECK ((mailout_delivery_count >= 0)),
    CONSTRAINT ck_mailout_request_hash CHECK ((octet_length(mailout_request_hash) = 32)),
    CONSTRAINT ck_mailout_state CHECK (((mailout_state)::text = ANY ((ARRAY['open'::character varying, 'ready'::character varying, 'held'::character varying, 'completed'::character varying, 'cancelled'::character varying])::text[])))
);


--
-- Name: TABLE mailout; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.mailout IS 'One message going to many recipients, handed to Clip whole by an app.';


--
-- Name: COLUMN mailout.mailout_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_id IS 'The app''s own id for the mailout, for example the id of a mailout in the calling app. Submitting the same id again returns the existing mailout instead of creating a second one.';


--
-- Name: COLUMN mailout.mailout_request_hash; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_request_hash IS 'SHA-256 of the submitted content in a fixed order. A repeat of the id with a different hash is a different mailout claiming the same id, and is refused.';


--
-- Name: COLUMN mailout.mailout_label; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_label IS 'What a person would call it, for example the mailout''s name. Shown to operators; never sent.';


--
-- Name: COLUMN mailout.mailout_domain; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_domain IS 'The sending domain, which decides whose courier credentials carry the mail.';


--
-- Name: COLUMN mailout.mailout_sender_address; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_sender_address IS 'The Sender header, when the mailbox that sends differs from the author in From.';


--
-- Name: COLUMN mailout.mailout_variables; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_variables IS 'The app''s own name-value pairs, passed to the courier with every message and quoted back in every delivery event.';


--
-- Name: COLUMN mailout.mailout_subject; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_subject IS 'The subject every delivery uses unless it carries its own. The same holds for html and text.';


--
-- Name: COLUMN mailout.mailout_send_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_send_at IS 'When the mailout is due. Null means as soon as possible.';


--
-- Name: COLUMN mailout.mailout_state; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_state IS 'open: still being filled, never sent. ready: sealed and waiting or sending. held: paused by an operator. completed: every delivery has an outcome. cancelled: stopped; deliveries not yet sent never will be.';


--
-- Name: COLUMN mailout.mailout_delivery_count; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_delivery_count IS 'How many deliveries the mailout holds, kept here so a listing does not count them.';


--
-- Name: COLUMN mailout.mailout_sealed_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_sealed_at IS 'When the app declared the mailout complete. Only a sealed mailout is ever sent.';


--
-- Name: COLUMN mailout.mailout_completed_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_completed_at IS 'When the last delivery got an outcome and the mailout stopped needing a worker.';


--
-- Name: COLUMN mailout.mailout_held_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_held_at IS 'When the mailout was last put on hold. Kept after a release, as a record that it was held.';


--
-- Name: COLUMN mailout.mailout_held_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_held_by IS 'Who put it on hold: the app and key prefix, as handle/prefix.';


--
-- Name: COLUMN mailout.mailout_cancelled_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_cancelled_at IS 'When the mailout was cancelled. A cancelled mailout is never sent again.';


--
-- Name: COLUMN mailout.mailout_cancelled_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_cancelled_by IS 'Who cancelled it: the app and key prefix, as handle/prefix.';


--
-- Name: COLUMN mailout.mailout_swept_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_swept_at IS 'When the bodies and files of this mailout were removed to save space. Null while it still has them. Statuses, subjects and courier message ids are never removed.';


--
-- Name: COLUMN mailout.mailout_priority; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout.mailout_priority IS 'What the X-Priority header of every message in this mailout says, as the app gave it. Null sends no such header.';


--
-- Name: mailout_attachment; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mailout_attachment (
    mailout_attachment_id uuid DEFAULT gen_random_uuid() NOT NULL,
    mailout_id uuid NOT NULL,
    mailout_attachment_name character varying(255) NOT NULL,
    mailout_attachment_disposition character varying(10) NOT NULL,
    mailout_attachment_content_id character varying(200),
    mailout_attachment_content_type character varying(255) NOT NULL,
    mailout_attachment_size bigint NOT NULL,
    mailout_attachment_sha256 bytea NOT NULL,
    mailout_attachment_created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_mailout_attachment_content_id CHECK ((((mailout_attachment_disposition)::text = 'inline'::text) = (mailout_attachment_content_id IS NOT NULL))),
    CONSTRAINT ck_mailout_attachment_disposition CHECK (((mailout_attachment_disposition)::text = ANY ((ARRAY['attachment'::character varying, 'inline'::character varying])::text[]))),
    CONSTRAINT ck_mailout_attachment_sha256 CHECK ((octet_length(mailout_attachment_sha256) = 32)),
    CONSTRAINT ck_mailout_attachment_size CHECK ((mailout_attachment_size >= 0))
);


--
-- Name: TABLE mailout_attachment; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.mailout_attachment IS 'A file sent with every message of a mailout. The bytes are on disk; this is the description.';


--
-- Name: COLUMN mailout_attachment.mailout_attachment_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout_attachment.mailout_attachment_name IS 'The file name the recipient sees.';


--
-- Name: COLUMN mailout_attachment.mailout_attachment_disposition; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout_attachment.mailout_attachment_disposition IS 'attachment: a file the recipient can open or save. inline: an image shown inside the html.';


--
-- Name: COLUMN mailout_attachment.mailout_attachment_content_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout_attachment.mailout_attachment_content_id IS 'For an inline image, the name the html refers to it by, as in <img src="cid:logo.png">. Null for an attachment.';


--
-- Name: COLUMN mailout_attachment.mailout_attachment_sha256; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.mailout_attachment.mailout_attachment_sha256 IS 'SHA-256 of the bytes, which is also the name of the file on disk.';


--
-- Name: migration; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.migration (
    filename text NOT NULL,
    applied_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: setting_override; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.setting_override (
    setting_override_key character varying(200) NOT NULL,
    setting_override_value character varying(1000) NOT NULL,
    setting_override_changed_by character varying(254) NOT NULL,
    setting_override_changed_at timestamp with time zone NOT NULL
);


--
-- Name: TABLE setting_override; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.setting_override IS 'A value chosen in the web app in place of the one configuration holds. One row per setting that has one; no row means configuration''s value is in force.';


--
-- Name: COLUMN setting_override.setting_override_key; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.setting_override.setting_override_key IS 'The setting''s full name, its sections joined by colons, for example Clip:Couriers:Active.';


--
-- Name: COLUMN setting_override.setting_override_value; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.setting_override.setting_override_value IS 'The value in force in place of configuration''s.';


--
-- Name: COLUMN setting_override.setting_override_changed_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.setting_override.setting_override_changed_by IS 'Who chose it, as operator/address.';


--
-- Name: app pk_app; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app
    ADD CONSTRAINT pk_app PRIMARY KEY (app_id);


--
-- Name: app_always_deliver pk_app_always_deliver; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_always_deliver
    ADD CONSTRAINT pk_app_always_deliver PRIMARY KEY (app_id, app_always_deliver_tag);


--
-- Name: app_domain pk_app_domain; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_domain
    ADD CONSTRAINT pk_app_domain PRIMARY KEY (app_id, app_domain_name);


--
-- Name: app_key pk_app_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_key
    ADD CONSTRAINT pk_app_key PRIMARY KEY (app_key_id);


--
-- Name: delivery pk_delivery; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery
    ADD CONSTRAINT pk_delivery PRIMARY KEY (delivery_id);


--
-- Name: delivery_event pk_delivery_event; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery_event
    ADD CONSTRAINT pk_delivery_event PRIMARY KEY (delivery_event_id);


--
-- Name: mailout pk_mailout; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mailout
    ADD CONSTRAINT pk_mailout PRIMARY KEY (mailout_id);


--
-- Name: mailout_attachment pk_mailout_attachment; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mailout_attachment
    ADD CONSTRAINT pk_mailout_attachment PRIMARY KEY (mailout_attachment_id);


--
-- Name: migration pk_migration; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.migration
    ADD CONSTRAINT pk_migration PRIMARY KEY (filename);


--
-- Name: setting_override pk_setting_override; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.setting_override
    ADD CONSTRAINT pk_setting_override PRIMARY KEY (setting_override_key);


--
-- Name: app ux_app_handle; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app
    ADD CONSTRAINT ux_app_handle UNIQUE (app_handle);


--
-- Name: app_key ux_app_key_prefix; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_key
    ADD CONSTRAINT ux_app_key_prefix UNIQUE (app_key_prefix);


--
-- Name: delivery_event ux_delivery_event_token; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery_event
    ADD CONSTRAINT ux_delivery_event_token UNIQUE (delivery_event_courier, delivery_event_token);


--
-- Name: delivery ux_delivery_number; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery
    ADD CONSTRAINT ux_delivery_number UNIQUE (delivery_number);


--
-- Name: mailout_attachment ux_mailout_attachment_name; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mailout_attachment
    ADD CONSTRAINT ux_mailout_attachment_name UNIQUE (mailout_id, mailout_attachment_disposition, mailout_attachment_name);


--
-- Name: ix_app_key_app; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_app_key_app ON public.app_key USING btree (app_id);


--
-- Name: ix_delivery_claimed; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_claimed ON public.delivery USING btree (delivery_claimed_at) WHERE ((delivery_status)::text = 'sending'::text);


--
-- Name: ix_delivery_courier_message; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_courier_message ON public.delivery USING btree (delivery_courier_message_id) WHERE (delivery_courier_message_id IS NOT NULL);


--
-- Name: ix_delivery_due; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_due ON public.delivery USING btree (delivery_next_attempt_at, delivery_number) WHERE ((delivery_status)::text = 'pending'::text);


--
-- Name: ix_delivery_event_delivery; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_event_delivery ON public.delivery_event USING btree (delivery_id, delivery_event_occurred_at DESC);


--
-- Name: ix_delivery_event_unmatched; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_event_unmatched ON public.delivery_event USING btree (delivery_event_received_at) WHERE (delivery_id IS NULL);


--
-- Name: ix_delivery_mailout; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_mailout ON public.delivery USING btree (mailout_id, delivery_number);


--
-- Name: ix_mailout_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_mailout_created ON public.mailout USING btree (mailout_created_at DESC, mailout_id DESC);


--
-- Name: ix_mailout_unswept; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_mailout_unswept ON public.mailout USING btree (mailout_completed_at, mailout_cancelled_at) WHERE ((mailout_swept_at IS NULL) AND ((mailout_state)::text = ANY ((ARRAY['completed'::character varying, 'cancelled'::character varying])::text[])));


--
-- Name: ux_app_always_deliver_tag; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_app_always_deliver_tag ON public.app_always_deliver USING btree (app_id, lower((app_always_deliver_tag)::text));


--
-- Name: ux_mailout_attachment_content_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_mailout_attachment_content_id ON public.mailout_attachment USING btree (mailout_id, mailout_attachment_content_id) WHERE (mailout_attachment_content_id IS NOT NULL);


--
-- Name: app_always_deliver fk_app_always_deliver_app; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_always_deliver
    ADD CONSTRAINT fk_app_always_deliver_app FOREIGN KEY (app_id) REFERENCES public.app(app_id);


--
-- Name: app_domain fk_app_domain_app; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_domain
    ADD CONSTRAINT fk_app_domain_app FOREIGN KEY (app_id) REFERENCES public.app(app_id);


--
-- Name: app_key fk_app_key_app; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.app_key
    ADD CONSTRAINT fk_app_key_app FOREIGN KEY (app_id) REFERENCES public.app(app_id);


--
-- Name: delivery_event fk_delivery_event_delivery; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery_event
    ADD CONSTRAINT fk_delivery_event_delivery FOREIGN KEY (delivery_id) REFERENCES public.delivery(delivery_id);


--
-- Name: delivery fk_delivery_mailout; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery
    ADD CONSTRAINT fk_delivery_mailout FOREIGN KEY (mailout_id) REFERENCES public.mailout(mailout_id);


--
-- Name: mailout fk_mailout_app; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mailout
    ADD CONSTRAINT fk_mailout_app FOREIGN KEY (app_id) REFERENCES public.app(app_id);


--
-- Name: mailout_attachment fk_mailout_attachment_mailout; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mailout_attachment
    ADD CONSTRAINT fk_mailout_attachment_mailout FOREIGN KEY (mailout_id) REFERENCES public.mailout(mailout_id);


--
-- PostgreSQL database dump complete
--


