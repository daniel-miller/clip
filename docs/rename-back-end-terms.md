# Rename "client" to "app" and "dispatch" to "mailout" in the back end

**Not started.** This is a reminder of work to do as a project of its own.

The people who run Clip are analysts and managers, and to them a client is a customer. The web app
has called the programs that send mail "apps" since 2026-12-23, as Bump does. The back end still
says "client", so one thing has two names, and anyone who reads both has to translate.

The same goes for "dispatch", which the web app has called a "mailout" since 2026-12-23. The two
renames touch the same API, tables and senders, so do them together.

## What still says "client" or "dispatch"

| Where | Examples |
| --- | --- |
| Database | The tables `client`, `client_key`, `client_domain` and `client_always_deliver`, their columns and constraints, and `dispatch.client_id`. The tables `dispatch` and `dispatch_attachment`, their columns, and `dispatch_id` wherever it is a foreign key |
| API routes | `/dispatches`, `/operator/dispatches` and `/operator/clients`, and everything under them |
| API filters | `?client=` on the operator dispatch and event lists |
| API answers | `clientHandle` and `clientName`, and `client` in an always-delivered rule. `dispatchId`, `dispatchLabel` and `dispatches` |
| Error messages to senders | "The client key was refused.", "This client has no dispatch with that id.", "The dispatch is not open." |
| Command line | `client add`, `client add-key`, `client revoke-key` and `client add-domain` |
| Configuration | `Client` in each entry of `Clip:Couriers:AlwaysDeliver` |
| Code | The `Clients` folders and the `Client...` types in `src/Clip.Api` and `src/Clip.Cli`, the `Dispatches` folder and the `Dispatch...` types beside them, and `Client`, `ClientPage`, `Dispatch`, `DispatchPage` and the like in `web/src` |
| Documents | `README.md` and `docs/deployment.md` |

`Clip:Operators:Broker:ClientSecret` keeps its name. It is the usual term for that secret, and has
nothing to do with these clients.

## What can break

- **Every sender posts to `/dispatches`** and keeps the `dispatchId` it gets back. Answer at both
  addresses, with both names, until no sender uses the old ones. This is the hardest part.
- **Senders with pages of their own** that say "dispatch" should change with Clip, or one thing has
  two names again.
- **Programs that send through Clip** may read `clientHandle` and `clientName` from `GET /me`.
  Answer with both names for a while, and drop the old ones once no sender reads them.
- **Going back a version.** A renamed table stops the previous version. Either accept that going
  back needs a restored database, or leave views under the old names for one release.
- **Configuration on each server.** Read `App` and `Client` in an always-delivered rule for one
  release. A rule missing either half stops the API at startup, so a rename in one step is an
  outage.
- **Scripts and runbooks** that call the command line or query the tables by name.

## Why "mailout"

"Dispatch" already has a meaning in e-learning: a course shared with another organization's
learning system. Anyone who works with both kinds has to ask which one a log line or a ticket
means. "Mailout" says email without explanation.

"Message" was ruled out because it already means each recipient's copy, "batch" because it means
the groups that recipients are added in, and "send" because it is also a verb, so "Cancel send" is
unclear. The weak spot is a single email: a password reset is an odd "mailout".

## Done when

- [ ] Every row in the table above says "app" or "mailout", or has a reason here not to.
- [ ] Senders have moved to the new names, and the old ones are gone from the API.
- [ ] The web app no longer translates: its filters, types and file names match the API's.
- [ ] This file is deleted.
