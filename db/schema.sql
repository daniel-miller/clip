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
-- Name: client; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.client (
    client_id uuid DEFAULT gen_random_uuid() NOT NULL,
    client_handle character varying(100) NOT NULL,
    client_name character varying(100) NOT NULL,
    client_is_enabled boolean DEFAULT true NOT NULL,
    client_created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_client_handle CHECK (((client_handle)::text ~ '^[a-z][a-z0-9-]*$'::text))
);


--
-- Name: TABLE client; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.client IS 'An application allowed to hand dispatches to Clip. One row per calling application.';


--
-- Name: COLUMN client.client_handle; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client.client_handle IS 'The name used in configuration, key prefixes and the operator UI. Lowercase letters, digits and hyphens.';


--
-- Name: COLUMN client.client_is_enabled; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client.client_is_enabled IS 'False refuses every request from the client without deleting its history.';


--
-- Name: client_always_deliver; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.client_always_deliver (
    client_id uuid NOT NULL,
    client_always_deliver_tag character varying(128) NOT NULL,
    client_always_deliver_is_added boolean NOT NULL,
    client_always_deliver_changed_by character varying(254) NOT NULL,
    client_always_deliver_changed_at timestamp with time zone NOT NULL,
    CONSTRAINT ck_client_always_deliver_tag CHECK ((((client_always_deliver_tag)::text = btrim((client_always_deliver_tag)::text)) AND ((client_always_deliver_tag)::text <> ''::text)))
);


--
-- Name: TABLE client_always_deliver; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.client_always_deliver IS 'A change made in the web app to the tags of a client''s mail that reach their recipient past the allow-list, one message to a dispatch. Configuration''s Clip:Couriers:AlwaysDeliver rules are the defaults; no row means they stand.';


--
-- Name: COLUMN client_always_deliver.client_always_deliver_tag; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_always_deliver.client_always_deliver_tag IS 'The tag the client puts on the dispatch, as it was written when the change was made. Matched without regard to case.';


--
-- Name: COLUMN client_always_deliver.client_always_deliver_is_added; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_always_deliver.client_always_deliver_is_added IS 'True when the tag is added to the client''s rules. False when it is one of configuration''s, taken away from this client.';


--
-- Name: COLUMN client_always_deliver.client_always_deliver_changed_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_always_deliver.client_always_deliver_changed_by IS 'Who made the change, as operator/address.';


--
-- Name: client_domain; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.client_domain (
    client_id uuid NOT NULL,
    client_domain_name character varying(253) NOT NULL,
    client_domain_created_at timestamp with time zone DEFAULT now() NOT NULL,
    client_domain_shows_outside_mail boolean DEFAULT false NOT NULL,
    CONSTRAINT ck_client_domain_name CHECK ((((client_domain_name)::text = lower((client_domain_name)::text)) AND ((client_domain_name)::text ~ '^[a-z0-9.-]+$'::text)))
);


--
-- Name: TABLE client_domain; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.client_domain IS 'The sending domains a client may use. One row per client and domain.';


--
-- Name: COLUMN client_domain.client_domain_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_domain.client_domain_name IS 'The domain as Mailgun knows it, lowercase, for example mg.example.org.';


--
-- Name: COLUMN client_domain.client_domain_shows_outside_mail; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_domain.client_domain_shows_outside_mail IS 'Whether the client''s managers see courier events on this domain that matched no delivery: mail the domain sent without this Clip. An operator sets it.';


--
-- Name: client_key; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.client_key (
    client_key_id uuid DEFAULT gen_random_uuid() NOT NULL,
    client_id uuid NOT NULL,
    client_key_prefix character varying(12) NOT NULL,
    client_key_hash bytea NOT NULL,
    client_key_label character varying(100),
    client_key_created_at timestamp with time zone DEFAULT now() NOT NULL,
    client_key_last_used_at timestamp with time zone,
    client_key_revoked_at timestamp with time zone,
    CONSTRAINT ck_client_key_hash CHECK ((octet_length(client_key_hash) = 32)),
    CONSTRAINT ck_client_key_prefix CHECK (((client_key_prefix)::text ~ '^[0-9a-f]{12}$'::text))
);


--
-- Name: TABLE client_key; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.client_key IS 'A credential a client presents as a bearer token. Several may be live for one client, so a key can be rotated without an outage.';


--
-- Name: COLUMN client_key.client_key_prefix; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_key.client_key_prefix IS 'The public part of the key, 12 hex characters. Safe to show in logs and the operator UI; it identifies the key without being able to authenticate as it.';


--
-- Name: COLUMN client_key.client_key_hash; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_key.client_key_hash IS 'SHA-256 of the secret part. The secret itself is shown once, when the key is issued, and is stored nowhere.';


--
-- Name: COLUMN client_key.client_key_label; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_key.client_key_label IS 'What the key is for, in the issuer''s words: the server or deployment that holds it.';


--
-- Name: COLUMN client_key.client_key_last_used_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_key.client_key_last_used_at IS 'Refreshed at most once a minute, so it says whether a key is still in use without a write on every request.';


--
-- Name: COLUMN client_key.client_key_revoked_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.client_key.client_key_revoked_at IS 'Set when the key is revoked. A revoked key is refused and never reinstated.';


--
-- Name: delivery; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.delivery (
    delivery_id uuid NOT NULL,
    delivery_number bigint NOT NULL,
    dispatch_id uuid NOT NULL,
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

COMMENT ON TABLE public.delivery IS 'One dispatch''s message for one recipient, and what became of it.';


--
-- Name: COLUMN delivery.delivery_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_id IS 'The client''s own id for the recipient. No two deliveries share one, in a dispatch or across dispatches, because the courier quotes it back as clip-delivery-id in every event.';


--
-- Name: COLUMN delivery.delivery_number; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_number IS 'Counts up as deliveries are stored, so a dispatch''s recipients keep the order the client submitted them in. The id cannot do this, because it is the client''s own and carries no order. It is the cursor for paging and carries no other meaning.';


--
-- Name: COLUMN delivery.delivery_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_name IS 'The recipient''s display name for the To header. Null sends the bare address.';


--
-- Name: COLUMN delivery.delivery_subject; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_subject IS 'This recipient''s own subject. Null means the dispatch''s. The same holds for html and text.';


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

COMMENT ON COLUMN public.delivery.delivery_is_past_allow_list IS 'True when the message reached a recipient who is not on the deployment''s allow-list, because Clip:Couriers:AlwaysDeliver names the client and tag of its dispatch.';


--
-- Name: COLUMN delivery.delivery_reason; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_reason IS 'Why the message was sent or shredded: allowed-recipient, always-delivered, not-allowed, not-alone or shredder. Null where every message is sent, before the message is handed over, and for a delivery older than this column.';


--
-- Name: COLUMN delivery.delivery_reason_detail; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery.delivery_reason_detail IS 'What the reason turned on. The allow-list entry for allowed-recipient, the tag for always-delivered and not-allowed, the number of messages in the dispatch for not-alone.';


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
    delivery_event_account character varying(100),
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

COMMENT ON COLUMN public.delivery_event.delivery_event_payload IS 'Everything the courier sent, as it arrived. Removed with the message bodies when the dispatch is swept; the columns beside it stay.';


--
-- Name: COLUMN delivery_event.delivery_event_account; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.delivery_event.delivery_event_account IS 'The courier''s identifier for the account the event came from. Null when the courier named none, or the event was stored before this column and its payload is gone.';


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
-- Name: dispatch; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.dispatch (
    dispatch_id uuid NOT NULL,
    client_id uuid NOT NULL,
    dispatch_request_hash bytea NOT NULL,
    dispatch_label character varying(200),
    dispatch_domain character varying(253) NOT NULL,
    dispatch_from_name character varying(200),
    dispatch_from_address character varying(254) NOT NULL,
    dispatch_reply_to character varying(254),
    dispatch_sender_address character varying(254),
    dispatch_tag character varying(128),
    dispatch_variables jsonb DEFAULT '{}'::jsonb NOT NULL,
    dispatch_subject character varying(998),
    dispatch_html text,
    dispatch_text text,
    dispatch_send_at timestamp with time zone,
    dispatch_state character varying(20) NOT NULL,
    dispatch_delivery_count integer NOT NULL,
    dispatch_created_at timestamp with time zone DEFAULT now() NOT NULL,
    dispatch_sealed_at timestamp with time zone,
    dispatch_completed_at timestamp with time zone,
    dispatch_held_at timestamp with time zone,
    dispatch_held_by character varying(254),
    dispatch_cancelled_at timestamp with time zone,
    dispatch_cancelled_by character varying(254),
    dispatch_swept_at timestamp with time zone,
    dispatch_priority character varying(20),
    CONSTRAINT ck_dispatch_delivery_count CHECK ((dispatch_delivery_count >= 0)),
    CONSTRAINT ck_dispatch_request_hash CHECK ((octet_length(dispatch_request_hash) = 32)),
    CONSTRAINT ck_dispatch_state CHECK (((dispatch_state)::text = ANY ((ARRAY['open'::character varying, 'ready'::character varying, 'held'::character varying, 'completed'::character varying, 'cancelled'::character varying])::text[])))
);


--
-- Name: TABLE dispatch; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.dispatch IS 'One message going to many recipients, handed to Clip whole by a client.';


--
-- Name: COLUMN dispatch.dispatch_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_id IS 'The client''s own id for the dispatch, for example the id of a mailout in the calling app. Submitting the same id again returns the existing dispatch instead of creating a second one.';


--
-- Name: COLUMN dispatch.dispatch_request_hash; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_request_hash IS 'SHA-256 of the submitted content in a fixed order. A repeat of the id with a different hash is a different dispatch claiming the same id, and is refused.';


--
-- Name: COLUMN dispatch.dispatch_label; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_label IS 'What a person would call it, for example the mailout''s name. Shown to operators; never sent.';


--
-- Name: COLUMN dispatch.dispatch_domain; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_domain IS 'The sending domain, which decides whose courier credentials carry the mail.';


--
-- Name: COLUMN dispatch.dispatch_sender_address; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_sender_address IS 'The Sender header, when the mailbox that sends differs from the author in From.';


--
-- Name: COLUMN dispatch.dispatch_variables; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_variables IS 'The client''s own name-value pairs, passed to the courier with every message and quoted back in every delivery event.';


--
-- Name: COLUMN dispatch.dispatch_subject; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_subject IS 'The subject every delivery uses unless it carries its own. The same holds for html and text.';


--
-- Name: COLUMN dispatch.dispatch_send_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_send_at IS 'When the dispatch is due. Null means as soon as possible.';


--
-- Name: COLUMN dispatch.dispatch_state; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_state IS 'open: still being filled, never sent. ready: sealed and waiting or sending. held: paused by an operator. completed: every delivery has an outcome. cancelled: stopped; deliveries not yet sent never will be.';


--
-- Name: COLUMN dispatch.dispatch_delivery_count; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_delivery_count IS 'How many deliveries the dispatch holds, kept here so a listing does not count them.';


--
-- Name: COLUMN dispatch.dispatch_sealed_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_sealed_at IS 'When the client declared the dispatch complete. Only a sealed dispatch is ever sent.';


--
-- Name: COLUMN dispatch.dispatch_completed_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_completed_at IS 'When the last delivery got an outcome and the dispatch stopped needing a worker.';


--
-- Name: COLUMN dispatch.dispatch_held_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_held_at IS 'When the dispatch was last put on hold. Kept after a release, as a record that it was held.';


--
-- Name: COLUMN dispatch.dispatch_held_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_held_by IS 'Who put it on hold: the client and key prefix, as handle/prefix.';


--
-- Name: COLUMN dispatch.dispatch_cancelled_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_cancelled_at IS 'When the dispatch was cancelled. A cancelled dispatch is never sent again.';


--
-- Name: COLUMN dispatch.dispatch_cancelled_by; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_cancelled_by IS 'Who cancelled it: the client and key prefix, as handle/prefix.';


--
-- Name: COLUMN dispatch.dispatch_swept_at; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_swept_at IS 'When the bodies and files of this dispatch were removed to save space. Null while it still has them. Statuses, subjects and courier message ids are never removed.';


--
-- Name: COLUMN dispatch.dispatch_priority; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch.dispatch_priority IS 'What the X-Priority header of every message in this dispatch says, as the client gave it. Null sends no such header.';


--
-- Name: dispatch_attachment; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.dispatch_attachment (
    dispatch_attachment_id uuid DEFAULT gen_random_uuid() NOT NULL,
    dispatch_id uuid NOT NULL,
    dispatch_attachment_name character varying(255) NOT NULL,
    dispatch_attachment_disposition character varying(10) NOT NULL,
    dispatch_attachment_content_id character varying(200),
    dispatch_attachment_content_type character varying(255) NOT NULL,
    dispatch_attachment_size bigint NOT NULL,
    dispatch_attachment_sha256 bytea NOT NULL,
    dispatch_attachment_created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_dispatch_attachment_content_id CHECK ((((dispatch_attachment_disposition)::text = 'inline'::text) = (dispatch_attachment_content_id IS NOT NULL))),
    CONSTRAINT ck_dispatch_attachment_disposition CHECK (((dispatch_attachment_disposition)::text = ANY ((ARRAY['attachment'::character varying, 'inline'::character varying])::text[]))),
    CONSTRAINT ck_dispatch_attachment_sha256 CHECK ((octet_length(dispatch_attachment_sha256) = 32)),
    CONSTRAINT ck_dispatch_attachment_size CHECK ((dispatch_attachment_size >= 0))
);


--
-- Name: TABLE dispatch_attachment; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON TABLE public.dispatch_attachment IS 'A file sent with every message of a dispatch. The bytes are on disk; this is the description.';


--
-- Name: COLUMN dispatch_attachment.dispatch_attachment_name; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch_attachment.dispatch_attachment_name IS 'The file name the recipient sees.';


--
-- Name: COLUMN dispatch_attachment.dispatch_attachment_disposition; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch_attachment.dispatch_attachment_disposition IS 'attachment: a file the recipient can open or save. inline: an image shown inside the html.';


--
-- Name: COLUMN dispatch_attachment.dispatch_attachment_content_id; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch_attachment.dispatch_attachment_content_id IS 'For an inline image, the name the html refers to it by, as in <img src="cid:logo.png">. Null for an attachment.';


--
-- Name: COLUMN dispatch_attachment.dispatch_attachment_sha256; Type: COMMENT; Schema: public; Owner: -
--

COMMENT ON COLUMN public.dispatch_attachment.dispatch_attachment_sha256 IS 'SHA-256 of the bytes, which is also the name of the file on disk.';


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
-- Name: client pk_client; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client
    ADD CONSTRAINT pk_client PRIMARY KEY (client_id);


--
-- Name: client_always_deliver pk_client_always_deliver; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_always_deliver
    ADD CONSTRAINT pk_client_always_deliver PRIMARY KEY (client_id, client_always_deliver_tag);


--
-- Name: client_domain pk_client_domain; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_domain
    ADD CONSTRAINT pk_client_domain PRIMARY KEY (client_id, client_domain_name);


--
-- Name: client_key pk_client_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_key
    ADD CONSTRAINT pk_client_key PRIMARY KEY (client_key_id);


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
-- Name: dispatch pk_dispatch; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.dispatch
    ADD CONSTRAINT pk_dispatch PRIMARY KEY (dispatch_id);


--
-- Name: dispatch_attachment pk_dispatch_attachment; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.dispatch_attachment
    ADD CONSTRAINT pk_dispatch_attachment PRIMARY KEY (dispatch_attachment_id);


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
-- Name: client ux_client_handle; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client
    ADD CONSTRAINT ux_client_handle UNIQUE (client_handle);


--
-- Name: client_key ux_client_key_prefix; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_key
    ADD CONSTRAINT ux_client_key_prefix UNIQUE (client_key_prefix);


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
-- Name: dispatch_attachment ux_dispatch_attachment_name; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.dispatch_attachment
    ADD CONSTRAINT ux_dispatch_attachment_name UNIQUE (dispatch_id, dispatch_attachment_disposition, dispatch_attachment_name);


--
-- Name: ix_client_key_client; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_client_key_client ON public.client_key USING btree (client_id);


--
-- Name: ix_delivery_claimed; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_claimed ON public.delivery USING btree (delivery_claimed_at) WHERE ((delivery_status)::text = 'sending'::text);


--
-- Name: ix_delivery_courier_message; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_courier_message ON public.delivery USING btree (delivery_courier_message_id) WHERE (delivery_courier_message_id IS NOT NULL);


--
-- Name: ix_delivery_dispatch; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_delivery_dispatch ON public.delivery USING btree (dispatch_id, delivery_number);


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
-- Name: ix_dispatch_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_dispatch_created ON public.dispatch USING btree (dispatch_created_at DESC, dispatch_id DESC);


--
-- Name: ix_dispatch_unswept; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_dispatch_unswept ON public.dispatch USING btree (dispatch_completed_at, dispatch_cancelled_at) WHERE ((dispatch_swept_at IS NULL) AND ((dispatch_state)::text = ANY ((ARRAY['completed'::character varying, 'cancelled'::character varying])::text[])));


--
-- Name: ux_client_always_deliver_tag; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_client_always_deliver_tag ON public.client_always_deliver USING btree (client_id, lower((client_always_deliver_tag)::text));


--
-- Name: ux_dispatch_attachment_content_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_dispatch_attachment_content_id ON public.dispatch_attachment USING btree (dispatch_id, dispatch_attachment_content_id) WHERE (dispatch_attachment_content_id IS NOT NULL);


--
-- Name: client_always_deliver fk_client_always_deliver_client; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_always_deliver
    ADD CONSTRAINT fk_client_always_deliver_client FOREIGN KEY (client_id) REFERENCES public.client(client_id);


--
-- Name: client_domain fk_client_domain_client; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_domain
    ADD CONSTRAINT fk_client_domain_client FOREIGN KEY (client_id) REFERENCES public.client(client_id);


--
-- Name: client_key fk_client_key_client; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.client_key
    ADD CONSTRAINT fk_client_key_client FOREIGN KEY (client_id) REFERENCES public.client(client_id);


--
-- Name: delivery fk_delivery_dispatch; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery
    ADD CONSTRAINT fk_delivery_dispatch FOREIGN KEY (dispatch_id) REFERENCES public.dispatch(dispatch_id);


--
-- Name: delivery_event fk_delivery_event_delivery; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.delivery_event
    ADD CONSTRAINT fk_delivery_event_delivery FOREIGN KEY (delivery_id) REFERENCES public.delivery(delivery_id);


--
-- Name: dispatch_attachment fk_dispatch_attachment_dispatch; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.dispatch_attachment
    ADD CONSTRAINT fk_dispatch_attachment_dispatch FOREIGN KEY (dispatch_id) REFERENCES public.dispatch(dispatch_id);


--
-- Name: dispatch fk_dispatch_client; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.dispatch
    ADD CONSTRAINT fk_dispatch_client FOREIGN KEY (client_id) REFERENCES public.client(client_id);


--
-- PostgreSQL database dump complete
--


