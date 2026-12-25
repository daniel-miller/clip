# Finish renaming "client" to "app" and "dispatch" to "mailout"

The people who run Clip are analysts and managers, and to them a client is a customer. "Dispatch"
already has a meaning in e-learning: a course shared with another organization's learning system. So
a program that sends through Clip is an "app", and what it hands over is a "mailout".

The database, the API, the command line, the web app and the documents have said so since
2026-12-24. **What is left is for the last sender to move, and then for the old names to go.**

Three of the four programs known to send through Clip had moved by 2026-12-25, each proven by a real
message. The fourth still uses the old names. They stay until its production release that uses the
new ones is live.

## What still answers to the old names

| Where | Old | New |
| --- | --- | --- |
| Addresses for senders | `/dispatches` and everything under it | `/mailouts` |
| The id in requests and answers there | `dispatchId` | `mailoutId` |
| Errors there | "dispatch", "client" | "mailout", "app" |
| `GET /me` | `clientHandle`, `clientName` | `appHandle`, `appName` |
| Each entry of `Clip:Couriers:AlwaysDeliver` | `Client` | `App` |
| Saved links to the web app | `/dispatches`, `/clients`, `?client=` | `/mailouts`, `/apps`, `?app=` |

The operator API and the command line changed outright: only Clip's own web app calls the first,
and `client add` is now `app add`.

`Clip:Operators:Broker:ClientSecret` keeps its name. It is the usual term for that secret, and has
nothing to do with these apps. The request hash also keeps the word `DispatchId` inside it, for
good: Clip compares a repeat with hashes it stored before the rename.

## Upgrading a server to the first version with the new names

- **Stop the API before migrating.** The version that is running cannot find the renamed tables. If
  it were sending at that moment, it could not record the result, and the message could go twice.
- **Going back** means stopping the API, running
  `db/reversals/023_rename_client_to_app_and_dispatch_to_mailout.sql`, and then deploying the older
  version. Nothing is lost either way, so no backup is restored.
- **No setting has to change first.** `Client` is still read in an always-delivered rule.
- **Scripts** that call the command line or query the tables by name change with it.

## Moving a sender

1. Post to `/mailouts` instead of `/dispatches`, and call the id `mailoutId`, in what is sent and in
   what is read back. Everything else is the same.
2. Read `appHandle` and `appName` from `GET /me`, if it reads the old ones.
3. Mail already submitted needs nothing. It is read, held and cancelled at the new address by the
   same id, and a repeat there is still recognized as a repeat.

4. A sender that has moved needs Clip 0.6.37 or later. To take Clip back to an older version, take
   the sender back first.

A sender with pages of its own that say "dispatch" should change them too, or one thing has two
names again. One of the three still has such pages.

## Done when

- [ ] Every sender uses the new names. Three of four do.
- [ ] `App` has replaced `Client` in every server's always-delivered rules.
- [ ] `OldNamesFilter`, the `dispatches` routes, `MailoutRequest.DispatchId`, the old names in
  `GET /me` and `AlwaysDeliverRule.Client` are deleted, with `OldNamesTests`.
- [ ] This file is deleted.
