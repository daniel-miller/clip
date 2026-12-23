# Handoff: Clip couriers page

## Overview
Rework of the operator page at `/couriers` (`web/src/routes/CouriersPage.tsx`), which shows how an environment sends mail. The page holds the right facts, but it puts them in the wrong order and uses the wrong styles:
- **The key fact comes last.** Mail to anyone outside the allow-list is shredded, but that's said in small grey text at the foot of the third card.
- **The subtitle is too long.** It runs three sentences over two lines, and "Settings page" isn't a link.
- **Mailgun has a card of its own** although it only describes the active courier, which leaves an empty space under it in the right column.
- **Each card's only heading is an eyebrow** on a tinted bar. Loom's rule: an eyebrow is never the only heading of a card that has a title slot.
- **The courier's name is a badge.** "mailgun" sits in a solid primary badge, so it reads as a status or a button.
- **The always-delivered rules break mid-word.** They're right-aligned mono ("lms tagged Notification: / PasswordResetRequested"), when each is a client and a tag.

The rework:
- leads with one line saying who mail really reaches;
- merges the Mailgun details into one courier card;
- shows the allow-list as chips and the always-delivered rules as a two-column table;
- uses sentence-case card titles;
- moves each explanation next to the thing it explains.

## About the design files
`Clip Couriers.dc.html` is a **design reference in HTML**, not production code. Its dashed "Mock-up state" switch is not part of the page; leave it out. It shows three states:
- **Test**: Mailgun, with an allow-list.
- **Test**: Shredder chosen on Settings.
- **Live**: Mailgun, with no list.

The domains, the client handle `lms` and the operator address are stand-ins (`example.com`), not real values. The prototype needs a `support.js` runtime that isn't committed, so read its markup and script block.

Build with Clip's existing components (`PageHeader`, `Card`, `Badge`, `Tooltip`, `Table`) and Loom tokens. Use the palette's tokens, never the prototype's raw `oklch` values.

## Layout
`PageContainer`, 20px gaps, top to bottom.

### 1. PageHeader
- **Title:** "Couriers", followed by an **environment `Badge`** showing `c.environment` (Test, Live and so on). Use the same environment colors as the app's environment marker elsewhere; Live gets the strong `env-live` treatment.
- **Subtitle:** one fragment, "How this environment sends mail, and who it really reaches". The configuration sentence moves to the page footnote (section 5).

### 2. Reach strip (new)
One full-width strip under the header: a `Card` with 14px 16px padding, a leading icon, a 16px semibold headline, a 14px muted detail line, and an optional link on the right. The state is the existing `MailReach` (`nobody | allowed | everyone`); if the API doesn't return it on `/operator/couriers`, derive it on the client:
- `nobody` when the active courier is `shredder`;
- `allowed` when `allowedRecipients` is not empty;
- `everyone` otherwise.

| Reach | Icon | Tint | Headline | Detail | Link |
| --- | --- | --- | --- | --- | --- |
| `allowed` | `fa-filter` | primary at 5%, border primary at 25% | "Mail reaches only {list joined with "and"}". With more than three entries: "Mail reaches only {n} addresses and domains" | "Everything else is shredded, except {n} always-delivered tags." Leave out the exception when n = 0. | "See shredded mail" → `/shredded` |
| `nobody` | `fa-ban` | muted fill, hairline border | "Mail reaches nobody" | "The Shredder courier accepts every message and sends none. Each is kept as a file to look at." | "See shredded mail" → `/shredded` |
| `everyone` | `fa-globe` | white, hairline border | "Mail reaches everyone it is addressed to" | "No allow-list is set in this environment." | none |

Don't use danger or warning colors here. Every state is a valid configuration; the strip informs, it doesn't alarm.

### 3. Courier card (merges Active courier and Mailgun)
- **Title:** `CardTitle` "Courier: {display name}". Show `mailgun` as "Mailgun" and `shredder` as "Shredder" through a display-name map; the machine name goes in the `title` attribute. Beside the title, a small link **"Change on Settings"** → `/settings`.
- **Description**, 14px muted, under the title:
  - Mailgun: "Mail is handed to Mailgun, which delivers it."
  - Shredder: "Every message is accepted and none is sent. Each is kept as a file to look at."
  - Both are the current card notes.
- **When an operator's choice stands in for configuration** (`active !== configured`): one 13px line in `warning-strong` with `fa-circle-info`, "Chosen on the Settings page in place of configuration's `{configured}`." This replaces the "Configuration names" row and the start of the old note.
- **Definition rows** (label left, muted 14px; value right, 14px weight 500; hairline between rows):
  - **Worker:** `Badge` success "Running", or warning "Switched off" (as now).
  - **Sending domains** (Mailgun only): each domain on its own line in mono 14px, with the old card note as a 12px muted line under the values: "Listed when this environment holds a key for it". With no domains: "None" in muted.
  - **Delivery events** (Mailgun only): `Badge` success **"Receiving"** (renamed from "Accepted", which read as a verdict on the mail), or warning "Refused, no signing key". When receiving, a 12px link under it: "See delivery events" → `/events`.
  - **Message bodies kept for** (renamed from "Bodies kept for"): "{retainDays} days", with a 12px muted line "After a dispatch finishes". When `retainDays` is 0, "Ever".
- Rows for other couriers' settings follow the same pattern, shown only when that courier is active.

### 4. Allowed recipients card
- **Title:** `CardTitle` "Allowed recipients".
- **Shredder active:** a muted note first, "Not in force while Shredder is the courier: nothing is delivered to anyone."
- **With a list** (`allowedRecipients.length > 0`):
  - **Description**, 14px muted: "Mail is delivered only to these addresses and domains. Mail to anyone else is shredded, except a dispatch of one message whose client and tag are listed below."
  - **Delivered to** (13px weight 500 muted label): the entries as wrapping chips, mono 13px, hairline border, 6px radius, muted fill. Left-aligned, never right-aligned.
  - **Always delivered:** a small `Table` with two columns:
    - **Client:** handle in mono, linking to `/clients/{handle}`. About 30% of the width.
    - **Tag:** mono, wrapping at spaces or breaking long words. When `isConfigured` is false, add a 12px muted line under the tag: "Added on the client's page by {changedBy}". `changedBy` is in the data but not shown today.
  - Hide rules with `isRemoved` as now.
  - With no rules, one muted line: "No tags are always delivered."
  - A 12px muted footnote: "Change a client's tags on its page."
- **Without a list:** one 14px muted line, "No list is set, so mail reaches everyone it is addressed to." The reach strip already says so, so keep the card short.

### 5. Page footnote
A 12px muted line under the cards: "Only the active courier can be changed here, on the Settings page. Anything else on this page comes from configuration, and changing it means editing the configuration and restarting."

### Grid
The two cards sit side by side: `grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr))`, `align-items: start`. They stack below about 900px.

## Shared component: `GroupCard`
`components/GroupCard.tsx` renders its title with `lm-eyebrow` on a tinted bar, against Loom's eyebrow rule. It is also used by `ClientPage`, `DispatchPage`, `EventPage` and `SystemPage`.
- **Fix it in the component:** a sentence-case `CardTitle` (16px semibold) in the card's top padding, with no tinted bar and no bottom border under the title. That changes all five pages, which is intended, since the rule is Loom's.
- **Callers keep their title strings.** The eyebrow utility uppercases with CSS, so the strings are already sentence case in the source.
- **Right-aligned values:** `GroupCard` right-aligns every value. Keep that for single values, but give fields an `align: "start"` or `stacked` option (label above value) for lists. The couriers page needs it for Sending domains when there are several, and the other pages likely have lists too.

## Copy
- Sentence case throughout. Courier names are shown capitalized ("Mailgun", "Shredder"); machine names go in mono only where a machine value is the point (configured name, domains, tags, handles).
- "Accepted" → "Receiving". "Bodies kept for" → "Message bodies kept for". "Mail reaches" → "Delivered to".

## Interactions and behavior
- "Change on Settings", "See shredded mail", "See delivery events" and client handles are real links.
- No live refresh needed; this is configuration. Keep the current loading skeleton and error state.
- Responsive: the cards stack; chips wrap; the rules table keeps two columns down to phone width, with tags wrapping.
- Dark mode: tokens only; check the 5% primary tint on the reach strip.

## Data
No API change is required: everything above comes from `Couriers` (`environment`, `active`, `configured`, `mailgunDomains`, `receivesEvents`, `allowedRecipients`, `alwaysDeliver` with `isConfigured`, `isRemoved` and `changedBy`, `workerEnabled`, `retainDays`).

**Optional additions** that would make the status badges stronger:
- `workerLastBeatAt`, for "Running · last heartbeat 20 s ago";
- `lastEventAt`, for "Receiving · last event 3 min ago";
- `reach: MailReach`, so the client doesn't derive it.

Without them, the badges stay as they are.

## Open decisions
- Whether the reach strip should also appear on the dashboard for non-Live environments, so nobody mistakes a test environment's silence for a fault.
- Display names for any couriers other than Mailgun and Shredder.

## Files
- `Clip Couriers.dc.html`: the prototype, with its three mock-up states.
