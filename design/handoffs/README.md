# Design handoffs

Each folder here is a design handoff produced in Claude for a page of the Clip web app, to be applied to `web/`. A handoff is a proposal written before the work: once it is applied, the code is authoritative wherever the two disagree. Read them to learn why a page is shaped the way it is, not what it does today.

Clip follows the Loom design system (`daniel-miller/loom`), with Loom's reference app as the model.

## What is in a folder

The handoff's `README.md` and its `.dc.html` prototype. The prototype loads a `support.js` runtime that is not committed, so it does not render on its own; read its markup and script block for the intended structure and states.

## The handoffs

**Mail dashboard** (proposed 2026-12-14, applied by 2026-12-17, in `dc19356`). The dashboard at `/`: the flow status first, the window switch beside the figures it changes, the submitted figures as one pipeline with a split bar, color kept for state, and one line when the window is empty. Built differently: shredded and cancelled mail is a fourth outcome when there is any, so the parts add up to the messages; there is no "Review failures" button, because no list holds only the failures; the table keeps its status counts in place of the Delivered and Failed columns; the courier is in the footer line, not a fifth figure; the chosen period is kept on the page and not in its address. Changed since, on 2026-12-23: a client is called an app and a dispatch a mailout, and outside live a line above the flow says who mail reaches.

**Couriers** (proposed and applied 2026-12-23, in `ad5b55a` and `2d26b22`). The operator page at `/couriers`: one line first saying who mail really reaches, the Mailgun details folded into a single courier card, the allow-list as chips and the always-delivered rules as a client and tag table, sentence-case card titles in place of eyebrows (a change to the shared `GroupCard`), and each explanation beside the thing it explains. Built differently: the footnote also says that a client's tags are changed on its page, since they do not come from configuration alone; with the shredder active and no list, the second card says only that no list is set; the environment badge keeps the top bar's warning color for anything but live; and the tag, delivery status and payload cards took the new title too, because they sit beside `GroupCard`.

**Shredded mail** (proposed and applied 2026-12-23, in `d41d848` and `09e3046`). The operator page at `/shredded`: the subject given the width with its tag beneath, the reason as a short badge (including "Not recorded"), a Client column in place of From, extra recipients as a "+n" chip, rows grouped by dispatch with a switch back to each message, and search, reason, client and period filters applied on the client. Built differently: a client is called an app, as everywhere in the web app since the same day; the search parameter is `search`, as on the other lists, and a search term is not chipped; "By dispatch" is disabled during a search, not only unselected; the client and dispatch are looked up from the delivery and not kept in the file, so mail shredded earlier has them too; a missing app reads "Not known"; the period switch became a shared component that the dashboard uses as well.
