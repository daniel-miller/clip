# Deploying Clip

Clip runs on a Windows server as an IIS site per environment, with the web app at the site
root, the API as the site's `/api` application, and a Postgres database of its own. Octopus
deploys it, from four packages that `build\build.ps1` makes on a workstation, uploads, and
deploys. The scripts and paths below assume the server layout
`C:\srv\opt\<owner>\<env>\` for the app and `E:\srv\host\<owner>\<env>\` for its data, where
`<owner>` is the tenant the server keeps Clip under and `<env>` is `test` or `live`.

If you are standing up an environment for the first time, read "Before the first deploy" and
"Creating an environment". If the environment exists, "Deploying a version" is the whole job.

## What goes where

| Path | Holds |
| --- | --- |
| `C:\srv\opt\<owner>\<env>\Clip.Api\<version>\` | The API as Octopus installed it, with the environment's settings written into its `appsettings.json` |
| `C:\srv\opt\<owner>\<env>\Clip.Cli\<version>\` | The CLI and the migrations, with the same settings |
| `C:\srv\opt\<owner>\<env>\Clip.Web\<version>\` | The web app |
| `C:\srv\opt\<owner>\<env>\scripts\clip\` | Server scripts, refreshed by every deploy, plus `db-backup.json`, `age.exe` and `rclone.exe` |
| `E:\srv\host\<owner>\<env>\logs\clip\` | `serilog-<yyyymmdd>.log`, 31 days kept |
| `E:\srv\host\<owner>\<env>\logs\clip-watchdog\` | `watchdog-<yyyymmdd>.log`, 31 days kept |
| `E:\srv\host\<owner>\<env>\attachments\clip\` | Files sent with dispatches |
| `E:\srv\host\<owner>\<env>\shredder\clip\` | Mail the shredder kept, newest 500 |
| `E:\srv\host\<owner>\<env>\backups\clip\` | Database dumps, 10 days kept |
| `E:\srv\host\<owner>\<env>\pgdata\clip\` | The Postgres tablespace holding `clip_<env>` |

The folders on E: put the app's name inside each collection, so Clip can share a tenant's
folders with the tenant's other apps. Where the data belongs on another drive, pass
`-DataRoot`, such as `-DataRoot 'F:\srv\host'`, to `setup-environment.ps1` and to both
scheduled tasks' `register-` scripts, and name the same folder in the settings that hold a path.

The IIS site and the web app's pool are `<owner>.<env>.clip`, and the API's pool is
`<owner>.<env>.clip.api`. The database, its owner role and its tablespace are `clip_<env>`.

## Before the first deploy

- [ ] **DNS.** The environment's host name resolves to the server. A wildcard record that
  points somewhere else needs an explicit record in front of it.
- [ ] **The certificate.** The site's https binding needs a certificate that covers the host
  name. Find it by thumbprint: a wildcard certificate's subject can name a different domain
  from the one it serves.
- [ ] **The clients can reach it.** Each calling application calls Clip over https. Confirm
  port 443 is reachable from each client's server before anything depends on it.
- [ ] **.NET 10 hosting bundle** is installed.
- [ ] **`PGPASSWORD`** holds the postgres superuser's password in the session that runs setup.
- [ ] **The Postgres service account.** Setup grants it the tablespace folder. It assumes
  `NT AUTHORITY\NetworkService`; check with
  `(Get-CimInstance Win32_Service -Filter "Name like 'postgresql%'").StartName` and pass
  `-PostgresServiceAccount` if it differs.

## Creating an environment

Once per environment, in an elevated pwsh on the server:

```powershell
pwsh -ExecutionPolicy Bypass -File .\ops\setup-environment.ps1 -Owner <owner> -Environment live
```

It creates the folders above, the tablespace on E:, a database role with a generated password,
and the database. Running it again changes nothing that exists. At the end it shows the
connection string with the new role's password, once.

Then, in the Octopus project:

- [ ] **Connect the tenant** to the environment.
- [ ] **Set the environment's variables**, scoped to it. "Settings" below lists them;
  `Clip:Database:ConnectionString` is the string setup showed.
- [ ] **Add the deployment** to your deployments file, the one `build.ps1 -DeploymentsPath`
  reads. `build\deployments.example.psd1` shows its shape.

The first deploy creates the site, both pools and the `/api` application.

## Deploying a version

On the workstation:

```powershell
.\build\build.ps1 -Environment test
```

This runs the tests, asks Bump for the next version of `clip`, and writes
`Clip.Api.<version>.zip`, `Clip.Web.<version>.zip`, `Clip.Cli.<version>.zip` and
`Clip.Ops.<version>.zip` into `dist\`. It needs `FONTAWESOME_NPM_AUTH_TOKEN` set, for the web
app. It then uploads the four packages, creates the release, deploys it to `test`, waits for
the deployment, and asks the API for its version and its readiness. Pass `-Version 0.6.0` to
name the version yourself; leave out `-Environment` to build and stop.

`-BumpUrl` and `-SecretsPath` default to placeholders. Set your own once, in your PowerShell
profile:

```powershell
$PSDefaultParameterValues['build.ps1:BumpUrl'] = 'https://bump.example.com'
$PSDefaultParameterValues['build.ps1:SecretsPath'] = 'c:\path\to\secrets'
```

The Octopus project deploys a release in four steps, stopping at the first failure:

1. **Migrate.** Octopus installs `Clip.Cli` and runs `Clip.Cli.exe migrate`. A failed
   migration stops the deploy before IIS is touched.
2. **Web.** `Clip.Web` becomes the root of the site `<owner>.<env>.clip`, bound to the
   environment's host name.
   This step also turns anonymous authentication on and Windows authentication off for the site,
   and the `/api` application inherits both. Clip's own `web.config` files leave them out,
   because IIS locks those sections by default and answers HTTP 500.19 to a file that sets them.
   A site made any other way needs both set by hand.
3. **API.** `Clip.Api` becomes the `/api` application, in the pool `<owner>.<env>.clip.api`.
   The package's own `PostDeploy.ps1` then keeps that pool always running, never idling out and
   recycled once a day at 04:00, starts the API without waiting for a request, and lets the
   pool write its log, attachment and shredder folders.
4. **Scripts.** `Clip.Ops` goes into `scripts\clip`, leaving the other files there alone.

Why the API's pool never idles: the worker that sends scheduled mail lives inside the API
process. A pool that stops when nobody is calling is a mailout that does not go out.

- [ ] **Test before live.** Deploy a version to `test`, check it, then promote it with
  `.\build\build.ps1 -Version <version> -Environment live`. The packages are the same; only
  the variables differ. A lifecycle that runs `test` before `live` makes Octopus refuse a
  version for `live` that `test` has not run.
- [ ] **A recycle does not lose mail.** The old process finishes the batch it is in. A
  delivery it had claimed and not finished comes back after the 300-second lease.

### Changing a setting

Change the variable in Octopus, then deploy the version the environment is running again:

```powershell
.\build\build.ps1 -Version <version> -Environment test
```

A release keeps the variables it was created with. Deployed again from `build.ps1`, an existing
release has its variables refreshed first, which is how the change reaches the server.

### Going back

Deploy the earlier release again, from Octopus or with `build.ps1 -Version <earlier>`;
`build.ps1` refreshes its variables to the current ones on the way. Migrations are not undone,
so a migration must always leave the previous version able to run: add a column in one release,
start relying on it in the next.

## Settings

Each environment's settings and secrets are variables of the Octopus project, scoped to the
environment. Octopus writes them into the `appsettings.json` of the API and of the CLI, so the
two always reach the same database. It fills only the keys that `config/appsettings.json`
declares, which is why the committed file declares every one of them empty. A list or an
object, such as `Clip:Couriers:Mailgun:Domains` or `Clip:Operators:Companies`, is one variable
whose value is JSON.

🔒 marks a value that holds a secret. It does not mean the variable is marked sensitive in
Octopus. A sensitive value can never be read again, and changing it means typing the whole value
afresh, so adding one domain to a sensitive `Clip:Couriers:Mailgun:Domains` means retyping every
key in the list. Keep every variable plain while Clip is still changing often (decided
2026-12-11), and limit who can open the project's variables instead.

| Variable | Meaning |
| --- | --- |
| `Release:Environment` | `test` or `live`. Shown by `diagnostic/health` and written into issued keys |
| `Clip:Database:ConnectionString` | 🔒 Shown once by setup |
| `Serilog:WriteTo:0:Args:path` | `E:\srv\host\<owner>\<env>\logs\clip\serilog-.log` |
| `Clip:Attachments:Path` | `E:\srv\host\<owner>\<env>\attachments\clip` |
| `Clip:Couriers:Shredder:Path` | `E:\srv\host\<owner>\<env>\shredder\clip` |
| `Clip:Couriers:Active` | `shredder` or `mailgun` |
| `Clip:Couriers:Mailgun:Domains` | 🔒 One `{ Domain, ApiKey }` per sending domain, all in one Mailgun account |
| `Clip:Couriers:Mailgun:WebhookSigningKey` | 🔒 The HTTP webhook signing key of that Mailgun account. Without it every delivery event is refused |
| `Clip:Couriers:AllowedRecipients` | Addresses and `@domains` mail may really reach. Empty on live |
| `Clip:Couriers:AlwaysDeliver` | One `{ Client, Tag }` per kind of mail that reaches its recipient past `AllowedRecipients`, one message to a dispatch. These are the defaults; a client's managers add and take away tags on its page. Empty on live |
| `Clip:Operators:SessionSecret` | 🔒 At least 32 characters. Signs the session cookie |
| `Clip:Operators:Companies` | 🔒 Who may look at Clip and how they sign in. See "Letting people sign in" |
| `Clip:Health:Volumes` | Drives that must keep `MinFreeGigabytes` (5) free, as `["C:\\"]`. E: is checked through the attachments folder |
| `Clip:Worker:RetainDays` | Days after a dispatch finishes before its bodies and files are removed. 30 |

A missing or malformed value stops the API at startup with a sentence naming the key. That
shows as a 500.30 from IIS; the sentence is in the Windows Application event log, because the
log file is not open yet when configuration fails.

### Turning on Mailgun

- [ ] **Test.** Set `Active` to `mailgun`, add the domains and their keys, and list the test
  mailboxes in `AllowedRecipients`. Mail to anyone else is shredded and recorded as `shredded`.
  Add an `AlwaysDeliver` rule for each kind of mail a real person asks for on test, such as a
  password reset, by the client's handle and the tag it sends. A client's managers can change
  these later on its page without a restart.
- [ ] **Live.** The same, with `AllowedRecipients` left empty.
- [ ] **Use keys that have never been in git.** A Mailgun key an application once committed is
  in its history for good. Give Clip fresh ones.
- [ ] **Grant each client its domains** with the CLI (see below). A domain Clip holds a key
  for is still closed to a client that has not been granted it.
- [ ] **Prove it** with `POST /api/couriers/mailgun/test`, which sends one fixed message from
  a domain to an address and records nothing. On test, send it to an address in
  `AllowedRecipients`: any other is shredded, and the answer says `sends: false`.
- [ ] **Have Mailgun report back.** Set `WebhookSigningKey`, then in Mailgun add
  `https://<host>/api/couriers/mailgun/events` to each sending domain's webhooks for delivered,
  permanent failure and temporary failure. Without this every delivery stays `queued`. The
  address must be reachable from the internet, and it takes no client key: the signature is
  the credential. Test and live each get their own address; an event about the other
  environment's mail is kept for `RetainDays` and matches nothing.

### One Mailgun account

A deployment of Clip works with one Mailgun account. A dispatch names its sending domain, and the
domain's entry holds that domain's key. To send through a second account, set up a second
deployment, with a host name, database and settings of its own. The value of
`Clip:Couriers:Mailgun:Domains`, for two domains:

```json
[
  { "Domain": "mg.example.org", "ApiKey": "<a sending key for mg.example.org>" },
  { "Domain": "mail.example.com", "ApiKey": "<a sending key for mail.example.com>" }
]
```

- [ ] **The signing key is that account's.** An event signed by any other account is refused with
  406, which Mailgun does not retry, so point only this account's webhooks at the deployment.
- [ ] **Grant by client.** Give each client only the domains it sends from, so no client can
  send from another's.

### Letting people sign in

People sign in through their own company's identity provider, by way of that company's SAML
broker, and Clip is told an address and which company vouched for it. There are two kinds of
access, and both are lists in each company's entry of `Clip:Operators:Companies`:

| List | Sees |
| --- | --- |
| `Operators` | Every client's dispatches, shredded mail, clients and couriers |
| `Managers:<client>` | That client's dispatches, deliveries and shredded mail, and the client's own row with its keys. Holds, releases, cancels and retries mail, renames the client, takes sending domains away and deletes a revoked key. Anything else answers 404 |

An address is believed only from the company it is listed under. One company's identity
provider cannot vouch for a person on another company's list.

The value of `Clip:Operators:Companies` for a test environment with two companies, each
behind its own broker, with made-up addresses:

```json
{
  "acme": {
    "Name": "Acme",
    "Operators": ["someone@acme.example"],
    "Broker": {
      "BaseUrl": "https://sso.acme.example",
      "Audience": "clip-test",
      "ClientSecret": "<the secret sso.acme.example holds for clip-test>",
      "ReturnUrl": "https://test-clip.example.org/api/auth/ticket"
    }
  },
  "globex": {
    "Name": "Globex",
    "Managers": { "mailer": ["one@globex.example", "two@globex.example"] },
    "Broker": {
      "BaseUrl": "https://sso.globex.example",
      "Audience": "clip-test",
      "ClientSecret": "<the secret sso.globex.example holds for clip-test>",
      "ReturnUrl": "https://test-clip.example.org/api/auth/ticket"
    }
  }
}
```

- [ ] **Each broker knows the audience.** In the broker's own configuration, the audience
  `clip-<env>` has the company's `ClientSecret` above, character for character, and a return
  URL prefix of `https://<host>/api/auth/ticket`.
- [ ] **A secret that differs** shows as "This sign-in could not be completed" after the
  identity provider, and as a rejected ticket redemption for audience `clip-<env>` in the
  broker's log.
- [ ] **Prove it.** Open the web app, choose a company, sign in, and
  `https://<host>/api/auth/session` names you with your `role` and, for a manager, `clients`.

`Clip:Operators:DevOperator` must stay blank on a server. The API refuses to start otherwise.
On a workstation, `DevManagerOf` with a client's handle makes the dev sign-in a manager.

### Clients and keys

The CLI is installed with each version, with the environment's settings already in it:

```powershell
$root = 'C:\srv\opt\<owner>\test\Clip.Cli'
$cli = Get-ChildItem $root -Directory |
    Sort-Object CreationTime | Select-Object -Last 1
& "$cli\Clip.Cli.exe" client add mailer --name "Example Mailer"
& "$cli\Clip.Cli.exe" client add-domain mailer mg.example.org
& "$cli\Clip.Cli.exe" client add-key mailer --label "web-01"
```

Keys are easier in the web app: an operator opens a client from the Clients page, where each
key is listed by prefix and label, and issues or revokes one there. The CLI does the same for
scripts, and is the only way to add a client or grant a domain.

`add-key` prints the key once. It starts `clip_test_` or `clip_live_`, so a key pasted into
the wrong environment's configuration is visible as wrong.

## Scheduled tasks

Both are registered from the environment's own `scripts\clip` folder, elevated, after the
first deploy has put the scripts there. They appear under `\Clip\` in Task Scheduler; pass
`-TaskFolder` to put them somewhere else.

### The watchdog, in every environment

```powershell
& C:\srv\opt\<owner>\test\scripts\clip\register-check-clip.ps1
```

Every five minutes `check-clip.ps1` asks `/api/diagnostic/ready` and writes one line to the
watchdog log. It finds the host name to ask from IIS: the https binding of the site whose
application runs in the API's pool. Pass `-HostName` to ask another.

| The API | The watchdog |
| --- | --- |
| is ready | logs `ready` |
| does not answer | starts the API's pool, or recycles it if it claims to be running |
| answers, but its worker has stopped | recycles the API's pool |
| is not ready for another reason | logs which check failed, and restarts nothing |

The last row is deliberate. A full disk, a database that is down, or mail overdue because the
courier is refusing it are not cured by a restart, and a restart mid-batch is how a message is
sent twice. The task's last result is 0 for ready and non-zero otherwise.

- [ ] **Nobody is told.** The watchdog writes a log and a task result. Look at
  `Get-ScheduledTaskInfo` or the watchdog log, or add a notification to the task.

### The nightly backup, in live and in test

```powershell
$scripts = 'C:\srv\opt\<owner>\<env>\scripts\clip'
& "$scripts\register-create-db-backup.ps1" -ConfigPath "$scripts\db-backup.json"
```

At 05:30 in live, and 05:45 in test, `create-db-backup.ps1` dumps `clip_<env>` to
`E:\srv\host\<owner>\<env>\backups\clip`, removes dumps older than ten days, and with the
config also encrypts the dump with `age` and ships it to an R2 bucket with `rclone`. Both
environments ship into the one bucket, and the database's name in each object says whose it
is. Test is backed up so that a workstation can refresh its own database from it. The
checklist below is per environment: each has its own scripts folder, and so its own
`db-backup.json`, `age.exe` and `rclone.exe`.

- [ ] **`db-backup.json`** 🔒 beside the scripts, shaped like `db-backup.example.json`. SYSTEM
  read, Administrators full, inheritance off.
- [ ] **`age.exe` and `rclone.exe`** beside the scripts.
- [ ] **A bucket** for the copies, with a lifecycle rule that expires objects under `daily/`
  and a bucket lock shorter than that, so a stolen write token cannot delete the copies. A
  write token on the server, scoped to the bucket, and a read token wherever a restore
  happens.
- [ ] **An `age` key pair** for Clip alone. The public key is the `recipient` in the config.
  The private key never touches the server and is never stored in the bucket: keep it
  offline, in two places.
- [ ] **`PGPASSWORD` for SYSTEM.** The task runs `pg_dump` as `postgres`.
- [ ] **Restore** on a workstation with `tools\fetch-db-backup.ps1 -Restore`, which downloads
  the newest test copy (`-Environment live` for live's) with the read token, decrypts it with the private key,
  checks it, and hands it to `tools\restore-database.ps1`. Without `-Restore` it stops at
  the checked file.

## Verifying an environment

- [ ] `https://<host>/api/diagnostic/health` names the version and the environment.
- [ ] `https://<host>/api/diagnostic/ready` answers 200 with every check `ok`.
- [ ] From each client's server, `Invoke-RestMethod https://<host>/api/diagnostic/health`
  answers.
- [ ] With a client key, `GET /api/me` lists the client's domains.
- [ ] **A scheduled dispatch survives a recycle.** Submit a one-recipient dispatch with
  `sendAt` ten minutes out, recycle the `<owner>.<env>.clip.api` pool, and confirm it is sent
  at its time and once. This is the check that the pool really is always running: without it
  the API does not come back until something calls it.
