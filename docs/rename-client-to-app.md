# Rename "client" to "app" in the back end

**Not started.** This is a reminder of work to do as a project of its own.

The people who run Clip are analysts and managers, and to them a client is a customer. The web app
has called the programs that send mail "apps" since 2026-12-23, as Bump does. The back end still
says "client", so one thing has two names, and anyone who reads both has to translate.

## What still says "client"

| Where | Examples |
| --- | --- |
| Database | The tables `client`, `client_key`, `client_domain` and `client_always_deliver`, their columns and constraints, and `dispatch.client_id` |
| API routes | `/operator/clients` and everything under it |
| API filters | `?client=` on the operator dispatch and event lists |
| API answers | `clientHandle` and `clientName`, and `client` in an always-delivered rule |
| Error messages to senders | "The client key was refused.", "This client has no dispatch with that id." |
| Command line | `client add`, `client add-key`, `client revoke-key` and `client add-domain` |
| Configuration | `Client` in each entry of `Clip:Couriers:AlwaysDeliver` |
| Code | The `Clients` folders and the `Client...` types in `src/Clip.Api` and `src/Clip.Cli`, and `Client`, `ClientPage` and the like in `web/src` |
| Documents | `README.md` and `docs/deployment.md` |

`Clip:Operators:Broker:ClientSecret` keeps its name. It is the usual term for that secret, and has
nothing to do with these clients.

## What can break

- **Programs that send through Clip** may read `clientHandle` and `clientName` from `GET /me`.
  Answer with both names for a while, and drop the old ones once no sender reads them.
- **Going back a version.** A renamed table stops the previous version. Either accept that going
  back needs a restored database, or leave views under the old names for one release.
- **Configuration on each server.** Read `App` and `Client` in an always-delivered rule for one
  release. A rule missing either half stops the API at startup, so a rename in one step is an
  outage.
- **Scripts and runbooks** that call the command line or query the tables by name.

## Proposed: "dispatch" becomes "mailout"

**Not decided.** Proposed 2026-12-23. Decide it before the work above starts, because both renames
touch the same API, tables and senders, and one round of changes is cheaper than two.

"Dispatch" already has a meaning in e-learning: a course shared with another organization's
learning system. Anyone who works with both kinds has to ask which one a log line or a ticket
means. "Mailout" says email without explanation, and this repo's README already uses it.

- **Its weak spot is a single email.** A password reset is an odd "mailout". A page can show the
  subject and "1 recipient" there, and lean on the word less.
- **What was ruled out.** "Message" already means each recipient's copy, "batch" the groups that
  recipients are added in, and "send" is also a verb, so "Cancel send" is unclear.
- **The screens can go first,** as they did for "app". A sender with pages of its own that say
  "dispatch" should change with them, or one thing has two names again.
- **The API is the hard part.** Every sender posts to `/dispatches` and keeps the `dispatchId` it
  gets back. Answer at both addresses, with both names, until no sender uses the old ones.
- **In the database,** it is the tables `dispatch` and `dispatch_attachment`, their columns, and
  `dispatch_id` wherever it is a foreign key.

## Done when

- [ ] "Mailout" is accepted or turned down, and the section above says which.
- [ ] Every row in the table above says "app", or has a reason here not to.
- [ ] Senders have moved to the new names, and the old ones are gone from `GET /me`.
- [ ] The web app no longer translates: its filters, types and file names match the API's.
- [ ] This file is deleted.
