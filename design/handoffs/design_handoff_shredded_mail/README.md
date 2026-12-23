# Handoff: Clip shredded mail page

## Overview
Rework of the operator page at `/shredded` (`web/src/routes/ShreddedPage.tsx`), the list of messages Clip accepted and never sent. The page loads the shredder's newest 500 messages in one read and pages them on the client. Problems:
- **The subject is cut off.** It's truncated at about 30 characters, while Reason takes 28% of the width to repeat "This environment was set to shred all mail" on row after row.
- **Reason is blank on most rows.** Those messages were shredded before Clip recorded a reason, but the blank reads as missing data.
- **From is barely useful.** It's a few fixed sender addresses, cut off. Which client handed the mail over matters more, and it isn't shown.
- **"and 3 copied" is cut off** mid-word.
- **One dispatch fills a page.** A dispatch to nine people appears as nine near-identical rows.
- **The only filters are the two queue-name selects,** and only when the deployment has queues. There's no search, no reason filter and no period filter.

The rework:
- gives the subject the flexible width, with the tag under it;
- shows the reason as a short badge, including "Not recorded";
- adds a Client column;
- shows extra recipients as a "+n" chip;
- groups messages by dispatch, with a switch back to the flat list;
- adds search, reason, client and period filters, all applied on the client, since the full list is already loaded.

## About the design files
`Clip Shredded Mail.dc.html` is a **design reference in HTML**, not production code. Every row is invented, with addresses on `example.com` and `*.example` domains, never real recipients. The total of 198 and "41 dispatches" are hard-coded sample counts. The prototype needs a `support.js` runtime that isn't committed, so read its markup and script block.

Build with Clip's existing search-page pattern: `SearchContainer`, `SearchCard`, `SearchToolbar`, `SelectControl`, `FilterChips`, the `GridScroller`, `GridHeader`, `GridBody` and `GridRow` grid, `Pager` and `SearchEmpty`, plus the existing `ShreddedSheet` side panel. Use Loom tokens, not the prototype's raw `oklch` values.

## Layout

### 1. PageHeader
- **Title:** "Shredded mail", with the lock (`restricted`) as now.
- **Subtitle:** a fixed fragment, "Mail accepted and never sent. The newest {keep} messages are kept." It replaces the count, which moves to the results line (below), so the total appears once.
- When `isWriting` is false, the subtitle becomes "The shredder has no folder to write to here, so it only logs what it shreds", and the list shows its empty state. The footnote under the card goes away.

### 2. Toolbar (`SearchToolbar`)
Left to right, wrapping.
- **Search** (`Input`, magnifying glass, hidden label "Search shredded mail", placeholder "Search subject or recipient"). It matches `subject`, `to`, `cc` and `bcc`, case-insensitive substring, so "example.com" finds everything addressed to one organization.
- **Reason** (`SelectControl`): Reason: any · Shredder courier (`shredder`) · Not on allow-list (`not-allowed`) · Tag needs one recipient (`not-alone`) · Courier test (`shredder-test`) · Not recorded (`reason == null`).
- **Client** (`SelectControl`): Client: any, then each client present in the loaded list. Needs `client` on each message (see Data).
- **The existing queue-part selects** stay, after Client, shown only when the deployment has queue parts (as now).
- **Period**, a pill segmented control: Today · 7 days · 30 days · All (default). Measured on `writtenAt` in the reader's zone, as the rest of the app does.
- **Right side**, a pill switch: **By dispatch** (default) · **Each message**. When the search box is not empty, the list shows each message whatever the switch says, and the switch shows "Each message" as selected: a recipient search is about messages, and grouping would hide the match inside a collapsed row.

All filters live in the URL query string next to `queue1` and `queue2`: `q`, `reason`, `client`, `period`, `view`. Defaults are left out, and any change resets the page to 1 (the existing `update` helper).

### 3. Results line (above the grid, inside `FilterChips` or beside it)
- 13px; the count weight 500, then the active-filter chips with "Clear all", then "Newest first", right-aligned and muted.
- **Count**, stated once:
  - by dispatch, unfiltered: "41 dispatches, 198 messages";
  - by dispatch, filtered: "2 dispatches, 4 messages of 198";
  - each message: "198 messages", or "5 of 198 messages".

### 4. Grid
`GridScroller` `minWidth` 1000. Columns:

| Column | Width | Content |
| --- | --- | --- |
| Subject | flexible (the rest) | **Line 1:** the subject as the link-styled button that opens `ShreddedSheet` (as now), weight 500, ellipsis, full subject in `title`. On a dispatch row, a chevron toggle before it (`aria-expanded`, `aria-label` "Show the 9 messages") and a muted "9 messages" count chip after it. **Line 2:** the tag in 12px mono muted, when there is one. |
| To | 24% | The first recipient, ellipsis, then a **"+n"** chip (12px, hairline) for the rest, counting `cc` and `bcc` and, on a dispatch row, the other messages' recipients. The full list is in `title` (or a `Tooltip`). It replaces "and 3 copied". |
| Client | 11% | The client handle in mono 13px, linking to `/clients/{handle}`. It replaces From; the sender address moves into the sheet. |
| Reason | 15% | A `Badge` with a short label and the full `ReasonLine` text in a `Tooltip`. Variants: Shredder courier = `secondary`; Not on allow-list = `outline`; Tag needs one recipient = `warning`; Courier test = primary soft; Not recorded = `outline` with a dashed border and muted text. |
| Shredded | 165px | `formatAbsolute(writtenAt)` in mono 13px, as now. "ABT" is Clip's permanent-zone label, `PERMANENT_ZONES` in `lib/dates.ts`, and stays. |

- **Dispatch rows** start collapsed. Expanding one shows its messages as child rows: indented subject (44px), a muted row fill, one recipient each, and no tag line. Each child opens its own message in the sheet. A dispatch of one message renders as a plain row, with no chevron and no count.
- **Paging** counts top-level rows (dispatches, or messages in the flat view) at `PAGE_SIZE`, using the existing `Pager`.
- **Empty state:** the existing `SearchEmpty`, "No shredded message matches these filters", with **Clear filters**.

### 5. Side panel (`ShreddedSheet`)
Keep it, and add to the facts above the message frame, as `Fact` rows:
- **To** (all recipients, with cc and bcc labelled)
- **From** (the sender address, moved here from the grid)
- **Client** (linked)
- **Tag** (mono)
- **Dispatch** (linked, when known)
- **Why it was shredded** (as now, or "Not recorded" in muted)

In a dispatch, add **Previous** and **Next** buttons in the sheet header, so an operator can step through its messages without closing the panel.

### 6. Footer strip
One muted 13px line: "Select a subject to read the message in a side panel." It replaces the retention footnote, which is now in the subtitle.

## Data
- **Client-side filtering.** Search, Reason, Period and the view switch need no API change: the page already loads all `ShreddedList.items` (up to `keep`, 500) in one read. Keep `take: 500`.
- **Two fields to add to `ShreddedMessage`** in `/operator/shredded`:
  - `client` (handle), for the Client column and filter. The server knows which client's key submitted the delivery.
  - `dispatchId`, for grouping and the Dispatch link. `deliveryId` is already there; the server can resolve its dispatch.
  - Both are nullable for files written before the change. Messages without a `dispatchId` show as plain rows and never group; without a `client`, the cell shows "—" in muted text.
- **Until `dispatchId` exists,** don't group heuristically (for example by subject and minute): two dispatches with the same subject would merge. Ship the filters and columns first, and grouping when the field lands.

## Interactions and behavior
- Filters apply as they change; search is debounced lightly (150ms) since it runs on the client.
- Keyboard: the dispatch toggle and subject are separate focus stops; Enter on the subject opens the sheet; Escape closes it and returns focus to the row.
- Responsive: the toolbar wraps; below `md`, Client and Reason fold under the subject as a muted line, and the grid keeps Subject, To and Shredded.
- Dark mode: tokens only; check the dashed "Not recorded" badge stays visible.

## Open decisions
- Whether "Not recorded" rows (shredded before reasons were kept) should be hidden by default once they age out of the newest 500. They will disappear on their own, so probably no special handling.
- Whether to add a "Deliver to me" action in the sheet, re-sending a shredded message to the operator's own allowed address for checking how it renders. Not designed here; it needs care so it can never reach the original recipients.

## Files
- `Clip Shredded Mail.dc.html`: the prototype, with working search, reason, client and period filters, chips, the dispatch/message switch and expandable dispatch rows.
