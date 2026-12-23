# Design handoffs

Each folder here is a design handoff produced in Claude for a page of the Clip web app, to be applied to `web/`. A handoff is a proposal written before the work: once it is applied, the code is authoritative wherever the two disagree. Read them to learn why a page is shaped the way it is, not what it does today.

Clip follows the Loom design system (`daniel-miller/loom`), with Loom's reference app as the model.

## What is in a folder

The handoff's `README.md` and its `.dc.html` prototype. The prototype loads a `support.js` runtime that is not committed, so it does not render on its own; read its markup and script block for the intended structure and states.

## The handoffs

**Mail dashboard** (proposed 2026-12-14, not yet applied). The dashboard at `/`: the flow status first, the window switch beside the figures it changes, the submitted figures as one pipeline with a split bar, color kept for state, and one line when the window is empty. When it is applied, add the date, the commits and anything built differently here.

**Couriers** (proposed 2026-12-23, not yet applied). The operator page at `/couriers`: one line first saying who mail really reaches, the Mailgun details folded into a single courier card, the allow-list as chips and the always-delivered rules as a client and tag table, sentence-case card titles in place of eyebrows (a change to the shared `GroupCard`), and each explanation beside the thing it explains. When it is applied, add the date, the commits and anything built differently here.
