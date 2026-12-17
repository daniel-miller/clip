# Handoff: Clip mail dashboard

## Overview
Rework of the dashboard (`web/src/routes/DashboardPage.tsx`), the page that shows mail handed to Clip and what became of it. The page works, but it reads badly:
- When nothing is happening it is a grid of eight zeros, and the answer to "is mail flowing?" sits in the Mail flow card halfway down.
- The 24 hours / 7 days / 30 days switch sits at the top right as if it governs the page, but it only changes the Submitted row and the clients table.
- Some zeros are indigo (tiles that link) and some black, so color carries no meaning.
- Tile labels and section labels are both uppercase eyebrows, so there is no hierarchy.
- "Open" reads like "opened" or "being sent", when it means a dispatch its client is still filling.

The rework:
- leads with the flow status;
- puts the window switch beside the figures it changes;
- shows the submitted figures as one pipeline with a split bar;
- keeps color for state;
- collapses to one line when the window is empty.

## About the design files
`Clip Mail Dashboard.dc.html` is a **design reference in HTML**. It is not production code. It has a dashed "Mock-up state" switch at the top (Idle; Busy, healthy; Held and failing) that is not part of the page; leave it out. Every count, timestamp and the client name "Example Mailer" (`mailer`) are sample data. The prototype loads a `support.js` runtime that is not committed, so it does not render on its own; read its markup and script block.

Rebuild with the components Clip already has (`PageHeader`, `Card`, `Badge`, `Tooltip`, the `MetricCard` replacement below, `Table` or the existing grid) and Loom:
- the `lm-eyebrow` utility and `SectionLabel` block;
- the Tabs pill pattern for the window switch;
- the reference app's `StatCard` pattern for clickable figures.

## Fidelity
High fidelity for structure, states and copy rules; token-first for color and type. Use the palette tokens, never the prototype's raw `oklch` values.

## Loom rules this page must follow
- **Eyebrows** (`lm-eyebrow`, `SectionLabel`) label a region of the page ("Submitted in the last 24 hours"). Loom says an eyebrow is "never the only heading of a card that has a title slot", so a tile's own label is **not** an eyebrow. `MetricCard` currently renders its label with `lm-eyebrow`; change that (see 3).
- **Tabular figures** go on numbers only (`tabular-nums`), never on body text (see the reference app's handoff `design_handoff_loom_alignment`, item 1).
- **Status colors** are reserved for state, always paired with a word: success for all sent, warning for held, destructive/danger-strong for behind and failures.

## Layout
`PageContainer`, 24px gaps, top to bottom:

### 1. PageHeader
- Title "Dashboard" with the lock icon, as now.
- **Subtitle folds in the client count:** "Mail handed to Clip by {n} client(s), and what became of it". The "Clients" tile goes; the count links to `/clients`, so make "{n} client(s)" in the subtitle that link.
- No action buttons. The window switch moves down (see 3).

### 2. Mail flow card (moved to the top)
One `Card` with three bands.

**Status band** (padding 16px). Left: the flow `Badge` from `flowOf()`. Right of it: a 16px semibold headline and a 14px muted detail line.

| `flowOf` state | Badge | Headline | Detail line |
| --- | --- | --- | --- |
| All sent (`success`) | check icon | "Nothing is waiting to be sent" | "Last message sent {absolute} ({relative})" |
| Scheduled (`outline`) | clock icon | "Messages are waiting for a later send time or a retry" | "{waiting} messages waiting. Last message sent …" |
| Sending (`default`) | paper-plane icon | "Messages are due and going out" | "{waiting} messages waiting, oldest due {relative}. Last message sent …" |
| Behind (`destructive`) | triangle icon | "A message has been due for {duration} and has not been sent" | "{held} dispatches held and {failed} messages failed in the last {window}. Last message sent …" (omit the parts that are zero) |

- **Behind** also tints the card: 4% danger background, border at 35% danger (Loom's `danger-tint`/`danger-line`). It shows two actions on the right: "Review held dispatches" (outline, `/dispatches?state=held`) and "Review failures" (default, the failed-delivery list or `/dispatches` filtered to failures, whichever exists). Show each action only when its count is above zero.
- **Held without Behind.** When held > 0 and the flow is not Behind, keep the flow badge and add a second `Badge` variant `warning`, "{held} held", linking to the held list. Held dispatches never send, so they don't make the flow Behind, but they do need someone to look at them.
- **Timestamps** use `formatAbsolute` in the text, not only in a `title` attribute: "Last message sent 2026-11-30 14:12 MST (2 weeks ago)". The relative time alone ("2 weeks ago") isn't enough on a page people screenshot into tickets.

**Right-now band** (top hairline). Four figures in a grid (4 → 2 → 1 columns), with 1px left hairlines between cells, each a clickable cell built on the reference app's `StatCard` pattern:
- sentence-case 13px label;
- 24px semibold number in ink with `tabular-nums`, faded to 40% ink when 0;
- a 12px muted note;
- a small chevron;
- hover fill on the whole cell.

| Label | Value | Note | Links to | Notes |
| --- | --- | --- | --- | --- |
| Waiting to send | `waiting` (messages) | "Messages" | `/dispatches?state=sealed` or the closest existing view | Keep the current hint text as the cell's tooltip. |
| Held dispatches | `held` (dispatches) | "Paused, needs review" when > 0, else "None paused" | `/dispatches?state=held` | Number in `warning-strong` when > 0. |
| Open dispatches | `open` (dispatches) | "Still being filled" | `/dispatches?state=open` | Renamed from "Open"; the tooltip keeps `stateText.open.meaning`. |
| Oldest message due | `oldestDueAt` as a duration ("2 h 14 min"), or "Nothing due" | "Behind after 5 minutes", or "Behind: over 5 minutes" when past `BEHIND_AFTER_MS` | none (not a link; no chevron) | Value in `warning-strong` when Behind. |

- **Courier** (operators only, as now): add it as a fifth cell, "Courier", with the active courier name in mono linking to `/couriers`. Or put it in the footer band as "Courier: {name}"; the footer is the lighter option.

**Footer band** (top hairline, muted strip, 12px muted): "As of {formatTime} · refreshes every 30 seconds".

### 3. Submitted section
- **Heading row:** `SectionLabel` as `h2`, "Submitted in the last {window}", with the window switch right-aligned on the same row. The switch keeps its role and `aria-pressed` buttons but takes the Loom Tabs pill look: muted well, 3px padding, selected segment white with `shadow-sm` and ink text, others muted. It replaces the bordered group with a solid primary segment. The URL keeps `days` as today.
- **One card** below it, holding the pipeline and the clients table.

**Pipeline** (padding 16px). A row that wraps: **Dispatches** → **Messages** → three outcomes. Each figure is a clickable cell like the right-now band: 13px label, 28px semibold `tabular-nums` number. Between the steps is a muted 13px `fa-arrow-right` at 50% opacity, `aria-hidden`.
- **The outcomes** group the existing `deliveries` counts:
  - **Delivered** = `delivered`.
  - **Failed or rejected** = `failed + rejected`. Number in `danger-strong` when > 0. The tooltip keeps the current hint, "They bounced, or the courier refused them. Open a dispatch to send its failed messages again."
  - **Not sent yet** = `pending + queued + sending`.
  - Cancelled and shredded are left out of the bar. If they're common, add them as a muted fourth outcome rather than hiding them, so the parts still add up to Messages.
- **Under each outcome:** its share of Messages, "99% of messages". Shares between 0 and 1 read "<1%", and between 99 and 100 read ">99%", so a partial share never rounds to 0% or 100%.
- **Split bar** under the row: 8px high, 4px radius, 2px surface gaps between segments.
  - Segment colors: Delivered in success, Failed or rejected in danger, Not sent yet in a muted slate.
  - The legend is the colored 8px square before each outcome label, so color is never the only key.
  - The bar is `aria-hidden`; the numbers carry the meaning.

**Clients table** (top hairline, inside the same card). Caption "By client" (16px semibold). Columns:
- Client: name as a link, handle under it in 12px mono muted.
- Dispatches and Messages: right-aligned, `tabular-nums`.
- Delivered: right-aligned, `tabular-nums`.
- Failed or rejected: right-aligned, `tabular-nums`, `danger-strong` and semibold when > 0.
- Last submitted: mono ISO timestamp plus a 12px muted relative note.
The current "What became of them" `StatusCounts` column can stay instead of Delivered and Failed if you prefer the full breakdown; the outcome split above already gives the summary.

**Empty window.** When `messages === 0` in the window, the card holds only one centered block instead of the pipeline and table:
- a muted `fa-inbox` icon;
- "No mail was submitted in the last {window}";
- the muted line "Pick a longer period to see earlier mail."

The flow card above still shows when the last message went out. This replaces both the four zero tiles and the table's own empty row.

## Copy
- Sentence case for labels, buttons and headlines; eyebrows render uppercase through the utility, so write them in sentence case in the source.
- "Open" becomes "Open dispatches" and "Held" becomes "Held dispatches", since both count dispatches while "Waiting to send" counts messages.
- Durations: "2 h 14 min", "40 seconds". Timestamps: absolute first, relative in brackets.

## Interactions and behavior
- Refresh every 30 seconds as now. Keep previous data while refetching (`keepPreviousData`), so the page doesn't flash.
- Every clickable cell is a real link (`<Link>`), with the whole cell as the hit area and `focus-visible` ring. Cells that don't link (Oldest message due) have no chevron and no hover.
- Tooltips: only on figures whose label needs explaining (Waiting to send, Held, Open, Failed or rejected), on the label's info icon or the cell, not on every tile.
- Responsive: the right-now grid goes 4 → 2 → 1 columns; the pipeline wraps with the arrows hidden below `sm`; the table scrolls horizontally inside its card.
- Dark mode: tokens only; check the 4% danger tint is still visible on the dark card.

## Data
No API change is needed for the core of this: `Dashboard` already has `waiting`, `held`, `open`, `oldestDueAt`, `lastSentAt`, `deliveries`, `asOf` and `clients`. Two small, optional additions:
- `failedInWindow` and `heldDispatchIds` (or just counts) for the Behind detail line. These can be derived on the client from `deliveries` and `held`.
- Whether a "failures" list view exists to link "Review failures" to. If not, link to `/dispatches` filtered to dispatches with failed deliveries, or leave the button out until it does.

## Open decisions
- **Threshold.** "Behind" uses `BEHIND_AFTER_MS` (5 minutes) from `lib/status.ts`. The page shows it as "Behind after 5 minutes"; read it from the constant so the two never drift.
- **Cancelled and shredded** in the outcome split: leave out (current proposal) or show as a muted fourth outcome.
- **Courier:** a fifth right-now cell or a footer line (operators only).

## Files
- `Clip Mail Dashboard.dc.html`: the prototype, with its three mock-up states and a working window switch.
