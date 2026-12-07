# GitHub connector for Umbraco Automate (community)

Automate actions for GitHub: dispatch workflows, create issues and comments, and commit files, with credentials owned by this package and kept out of the database.

[![Build](https://github.com/PascalA94/Umbraco.Community.Automate.GitHub/actions/workflows/build.yml/badge.svg)](https://github.com/PascalA94/Umbraco.Community.Automate.GitHub/actions/workflows/build.yml)
[![NuGet](https://img.shields.io/nuget/v/Umbraco.Community.Automate.GitHub)](https://www.nuget.org/packages/Umbraco.Community.Automate.GitHub)
[![NuGet downloads](https://img.shields.io/nuget/dt/Umbraco.Community.Automate.GitHub)](https://www.nuget.org/packages/Umbraco.Community.Automate.GitHub)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue)](https://github.com/PascalA94/Umbraco.Community.Automate.GitHub/blob/main/LICENSE)

A community package, not made or supported by Umbraco HQ. It is not affiliated with or endorsed by GitHub. "GitHub" is a trademark of GitHub, Inc.

Requires Umbraco 17.8.2 or later with Umbraco Automate 17.5.1 or later, or Umbraco 18.3.2 or later with Automate 18.5.1 or later. .NET 10. A line for Umbraco 19 (.NET 11) follows once Umbraco 19.0.0 is stable.

## What it does

When something happens in Umbraco, do something in GitHub:

- **Dispatch GitHub workflow:** runs a workflow that has a `workflow_dispatch` trigger, for example to rebuild a static front end. Returns the run id and URL.
- **Send GitHub repository dispatch:** sends a `repository_dispatch` event with a small payload to workflows that listen for it.
- **Create GitHub issue** and **Add GitHub issue comment:** open an issue when a form arrives or a page is unpublished, or comment on one. An optional dedupe key stops a retried step posting twice.
- **Create or update GitHub file:** commits a file (for example a published page as JSON or markdown) to a branch. Read the [warning](#create-or-update-file-read-this-first) first.
- **Get GitHub workflow run:** reads a run's status and conclusion, so a later step can react to the build you started.
- **Coalescing (opt-in):** 50 pages published in one go can give one dispatch, not 50.
- **Receive GitHub events (17.1.0 and 18.1.0):** start an automation when a release is published, a workflow run finishes or an issue is opened. A signature check proves the request came from GitHub, and **Read GitHub webhook event** turns it into outputs. See [Receive GitHub events](#receive-github-events).

### Why not the HTTP Request action?

HTTP Request can call the GitHub API, but then the token sits in the step settings, run data and exports, and anyone who can edit an automation can read it or send it somewhere else. Here the token and the list of repositories it may act on live in configuration, outside the database. A connection holds only a **name**. Nothing in a step, a run record, an export or the package's own log lines carries the token, and an action can only reach repositories on that credential's allow-list.

## Screenshots

![An automation that runs when a page is published: it dispatches a GitHub workflow, then opens a tracking issue.](https://raw.githubusercontent.com/PascalA94/Umbraco.Community.Automate.GitHub/main/assets/screenshots/01-automation-designer.png)

*An automation with a Content Published trigger, a workflow dispatch and an issue.*

![The Dispatch GitHub workflow step: repository, workflow file, ref and one workflow input.](https://raw.githubusercontent.com/PascalA94/Umbraco.Community.Automate.GitHub/main/assets/screenshots/02-dispatch-workflow.png)

*Dispatch GitHub workflow. The repository must be on the credential's allow-list. Workflow inputs are one row per input.*

![The Create GitHub issue step: repository, title, body, labels and a dedupe key.](https://raw.githubusercontent.com/PascalA94/Umbraco.Community.Automate.GitHub/main/assets/screenshots/03-create-issue.png)

*Create GitHub issue, with a dedupe key so a retried step does not open a second issue.*

![The GitHub connection settings: a credential name, not a token, and the coalescing options.](https://raw.githubusercontent.com/PascalA94/Umbraco.Community.Automate.GitHub/main/assets/screenshots/04-connection-settings.png)

*The connection holds only a credential name. The token itself stays in configuration.*

The repositories and names in these screenshots are made up.

## Compatibility

| Package version | Umbraco | Automate |
|---|---|---|
| 18.x | 18 (18.3.2 or later) | 18.5.1 or later |
| 17.x | 17 (17.8.2 or later) | 17.5.1 or later |
| 19.x | 19 | Not released yet: it follows Umbraco 19.0.0 stable |

GitHub.com only. GitHub Enterprise Server is not supported. The package sends `X-GitHub-Api-Version: 2026-03-10` on every request, so GitHub's answers keep the same shape when GitHub changes its default.

## Install

```bash
dotnet add package Umbraco.Community.Automate.GitHub
```

## Quick start

About fifteen minutes, from install to a working automation.

1. **Create a fine-grained token** on GitHub (Settings, Developer settings, Personal access tokens, Fine-grained tokens). Choose **only the repositories** you need, a short expiry, and the [permissions](#token-permissions) below.
2. **Install** the package and restart the site.
3. **Set the credential** in an environment variable or secret store, never in `appsettings.json`. Pick a name, for example `mysite`. See [Set up credentials](#set-up-credentials).
4. **Make sure Automate has a workspace** (Automate section, Workspaces) with a service account, a user group, and the connection you are about to make listed under **Allowed Connections**.
5. **Create a connection** (Automate, Connections, Create): **GitHub (fine-grained token)**. Enter the credential name, save, then press **Test connection**. Add it to the workspace's Allowed Connections.
6. **Build an automation**, for example **Content Published**, then **Dispatch GitHub workflow** with the repository, the workflow file name and the branch. **Save and publish** it.
7. **Publish a page** and open the automation's **Runs** tab. The step output has the run id and a link to the run on GitHub.

## Set up credentials

A credential is a **name** you choose (lower case letters and digits, 1 to 32 characters, for example `mysite`) plus values kept in configuration under `Umbraco:Automate:GitHub:Credentials:<name>:`.

| Part | Required | What it is |
|---|---|---|
| `Token` | yes | The fine-grained personal access token. Leading and trailing spaces and a trailing new line are removed. |
| `AllowedRepositories` | yes | Comma-separated `owner/name` list, for example `acme/website,acme/docs`. An action naming any other repository fails before a request is sent. An empty list allows nothing. Matching ignores case and never follows a rename: if a repository is renamed or transferred, list its new name. |
| `AllowedBranches` | no | Comma-separated branch names *Create or update file* may commit to. Not set means any branch. Exact match, case-sensitive. |
| `AllowedPathPrefixes` | no | Comma-separated folders *Create or update file* may write under, for example `content/,data/pages`. Not set means any path outside `.github`. |
| `WebhookSecret` | only to [receive events](#receive-github-events) | The secret you give GitHub when you add the webhook. At least 32 characters. |

Set them as environment variables, a secret store or Key Vault. **Do not put them in `appsettings.json`**: Test connection warns if the token comes from there, because that file is usually committed.

```bash
export Umbraco__Automate__GitHub__Credentials__mysite__Token='<the token from GitHub>'
export Umbraco__Automate__GitHub__Credentials__mysite__AllowedRepositories='acme/website'
export Umbraco__Automate__GitHub__Credentials__mysite__AllowedBranches='main'
export Umbraco__Automate__GitHub__Credentials__mysite__AllowedPathPrefixes='content/'
```

- **Azure:** App Service application settings (or Key Vault references) with the same names.
- **Umbraco Cloud:** the credential store reads configuration, so Cloud environment settings should work. Whether each Cloud environment resolves its own value has **not been verified**. Check it on your project before you rely on it.
- The `Umbraco:Automate:GitHub:Credentials` section is deliberately kept out of Automate's `AllowedConfigurationKeyPrefixes`. **Never add `Umbraco:Automate` to that list.** It would let any automation author read the token through the HTTP Request action. The package logs a Critical message at start-up and refuses to read the credential if it finds this, but it cannot stop the exposure. If it ever happened, revoke the token and purge run records. Changes to the list need a restart.

### Token permissions

Use a **fine-grained** token limited to the repositories on the allow-list. Metadata is read-only and always on. Per GitHub's documentation, each action needs:

| Action | Repository permission |
|---|---|
| Dispatch GitHub workflow | Actions: Read and write |
| Get GitHub workflow run | Actions: Read |
| Send GitHub repository dispatch | Contents: Read and write |
| Create or update GitHub file | Contents: Read and write |
| Create GitHub issue, Add GitHub issue comment | Issues: Read and write |

These were checked together on a token with all three set to Read and write, not one at a time. Comments on a **pull request** were not tested (GitHub may want Pull requests access for those). A write with a read-only permission fails as `Authentication` ("The token does not have permission for this action."), so a missing permission is easy to spot. Give each token only what its automations use, and set it to expire.

## Use

1. **Create a connection** in Automate: **GitHub (fine-grained token)**, then enter the credential name.
2. **Test connection.** It reads the credential, then reads the first allowed repository. **Nothing is changed on GitHub.**
3. **Add an action** to an automation and fill in its settings.

### Connection settings

| Setting | Default | Notes |
|---|---|---|
| Credential name | | A name, never a token. Pasting a token or a secret reference here is refused when you save. |
| Coalesce seconds | 0 | For the two dispatch actions only. `0` dispatches every request at once and returns the run id. Above 0 (up to 600), see [Coalescing](#coalescing). |
| Maximum wait seconds | 300 | Only used when Coalesce seconds is above 0. A steady trickle still dispatches at least this often. |

### Dispatch GitHub workflow

| Setting | Notes |
|---|---|
| Repository | `owner/name`, on the credential's allow-list. |
| Workflow | The file name (for example `build.yml`) or the numeric id. The workflow needs a `workflow_dispatch` trigger. |
| Ref | The branch or tag to run on. Default `main`. |
| Inputs | Optional rows of name and value, matching the inputs the workflow declares. Values are text and may use bindings. At most 25. |

Output: `Status` (`Sent`, `Queued` or `Joined`), `BatchId` (only when `Queued` or `Joined`), `RunId` and `RunUrl` (only when `Sent`).

### Send GitHub repository dispatch

| Setting | Notes |
|---|---|
| Repository | As above. |
| Event type | The `event_type` your workflow lists under `on: repository_dispatch: types`. Letters, digits, dot, underscore, colon and hyphen. |
| Client payload | Optional rows of name and value, read in the workflow as `github.event.client_payload.<name>`. Values are text. GitHub allows at most 10. |

Output: `Status` and `BatchId`, as above.

### Create GitHub issue

| Setting | Notes |
|---|---|
| Repository | As above. |
| Title, Body | The title is required (256 characters). The body is GitHub Markdown, up to 65,536 characters. |
| Labels, Assignees | Comma-separated. At most 20 labels and 10 assignees. |
| Dedupe key | Optional. See [Dedupe](#dedupe). |

Output: `Number`, `Url`, `Duplicate`.

### Add GitHub issue comment

| Setting | Notes |
|---|---|
| Repository | As above. |
| Issue number | The issue or pull request number, for example the `Number` output of a Create GitHub issue step. A positive whole number, written as text so an empty binding gives a clear error. |
| Comment | GitHub Markdown, up to 65,536 characters. |
| Dedupe key | Optional. See [Dedupe](#dedupe). |

Output: `CommentId`, `Url`, `Duplicate`.

### Get GitHub workflow run

| Setting | Notes |
|---|---|
| Repository | As above. |
| Run id | The `RunId` output of a Dispatch GitHub workflow step. **That output is only set when the connection's Coalesce seconds is 0.** |

Output: `Status` (`queued`, `in_progress`, `completed` and so on), `Conclusion` (`success`, `failure` and so on, empty until the run has completed), `Completed`, `Url`. The step reads once: to wait for a build, use a separate automation or a later trigger.

### Create or update file: read this first

A step of this kind **commits to your repository.** Two things follow from that.

- **Anyone who can build or edit an automation in the workspace can commit to every repository and branch on the credential's allow-list.** The token needs *Contents: write*, which is push access, and a repository's CI often runs what is committed. That reaches further than the one file: a script or a workflow-adjacent file that another job runs is code execution on your build server.
- **The package limits the damage but cannot remove it.** It never force-pushes. It writes only to the branch named in the step. It never writes under `.github` (workflows and CODEOWNERS), whatever the step says. It refuses `..`, `.git`, a leading slash and odd characters in a path. It is create-only unless the step turns **Overwrite** on. And you can restrict a credential to named branches and folders with `AllowedBranches` and `AllowedPathPrefixes`.

So: use a token that can reach **only** the repositories you list, use a private repository unless the content is public (the content leaves Umbraco for GitHub), set `AllowedBranches` to a branch that nothing deploys from, set `AllowedPathPrefixes` to a content folder, and keep branch protection on anything that does deploy. Only give people the workspace role if you would give them that access on GitHub.

| Setting | Notes |
|---|---|
| Repository, Branch | Fixed text. Bindings are off for these two, so content cannot steer a write to another repository or branch. |
| Path | For example `content/home.json`. Letters, digits, dot, underscore and hyphen, separated by single slashes, at most 255 characters. Bindings allowed. |
| Content | The file text (UTF-8), up to 1 MB by default. |
| Commit message | Up to 1,000 characters. |
| Overwrite an existing file | Off by default: the step fails if the file exists. On: the current file is replaced. |

Output: `CommitSha`, `FileUrl`.

Several steps writing to the **same branch at the same time** can see a conflict from GitHub, which fails the step as `Validation` ("Try again."). Let the step's retry deal with it, or run those writes one after another.

## Receive GitHub events

*Available from 17.1.0 and 18.1.0.* GitHub can call your site when something happens in a repository. The package adds an authenticator for Automate's **Webhook** trigger and an action that reads the event.

1. **Set a secret.** Make a long random one, for example `openssl rand -hex 32`, and set it as `Umbraco:Automate:GitHub:Credentials:<name>:WebhookSecret` the same way as the token. It must be at least 32 characters. It is read on each request, so changing it needs no restart.
2. **Make the automation.** Use the **Webhook** trigger, choose the authenticator **GitHub webhook secret** and enter the credential name. Add **Read GitHub webhook event** after it. Save and publish, then copy the automation's webhook address from the trigger. It looks like `https://<your site>/automate/webhook/<automation id>`.
3. **Add the webhook on GitHub** (repository Settings, Webhooks). Payload URL: that address. Content type: `application/json`. Secret: the one from step 1. Choose the events you want: Releases, Workflow runs and Issues are read; GitHub sends a `ping` when you save.

GitHub must be able to reach your site over HTTPS. For a local site, a tunnel such as Cloudflare Tunnel does it. Close the tunnel when you have finished.

**Read GitHub webhook event** reads `ping`, `release`, `workflow_run` and `issues` events. The event type comes only from the `X-GitHub-Event` header. Any other event, unreadable input or a body over 1 MiB gives `Parsed` false and a fixed `Warning`, and the step still succeeds.

| Setting | Notes |
|---|---|
| Body | Default `${ trigger.body }`. |
| Headers | Default `${ trigger.headers }`. |

Outputs: `Parsed`, `Warning`, `Event`, `Action`, `Repository`, `Sender`; for a release `ReleaseTag`, `ReleaseName`, `ReleaseUrl`, `Prerelease`, `Draft`; for a workflow run `WorkflowName`, `RunId`, `RunNumber`, `Status`, `Conclusion`, `RunUrl`, `HeadBranch`; for an issue `IssueNumber`, `IssueTitle`, `IssueUrl`, `Labels` (comma-separated). Text from GitHub is cleaned and shortened, and links are kept only when they point inside the event's own repository on github.com. A `ping` carries only `Event` and `Repository`.

**Treat these outputs as other people's text.** `Sender`, `ReleaseTag`, `ReleaseName`, `WorkflowName`, `HeadBranch`, `IssueTitle` and `Labels` are set by other people: on a public repository, anyone who can open an issue or push a branch. Do not bind them into a workflow input that a workflow then uses inside a `run:` step, into file content, or into an AI prompt without treating them as data. Cleaning removes control, bidi and tag characters; it does not make text safe to run.

What the authenticator checks, in order: exactly one `X-Hub-Signature-256` header in the form `sha256=<64 hex digits>`; a secret of at least 32 characters; a body that is not empty and not over 25 MiB; an HMAC-SHA256 of the raw body that matches; an `X-GitHub-Delivery` header that is present once and is a GUID (a check that the sender looks like GitHub; its value is not used for anything else); and a signed body that has not been accepted before for this automation. Anything else is refused with 401 and no run starts. Both signature headers GitHub sends (`X-Hub-Signature-256` and the older SHA-1 `X-Hub-Signature`) are left out of the stored run, so a run never holds a body together with its signature.

- **Replays:** a request whose body GitHub signed is accepted once per hour per automation. Replaying the same signed request is refused for an hour, even with a changed `X-GitHub-Delivery` header, because that header is not covered by the signature and the signed body is the only thing a replayer cannot change.
- **Redeliver:** GitHub's Redeliver button resends the same body, so a delivery your site already accepted is refused for the next hour, even if its run then failed. A delivery that never reached your site can be redelivered at once.
- **No timestamp:** GitHub signs none, so after an hour, or after a restart (the memory is in each server's own memory), the same signed request is accepted again.
- **Identical bodies count as one.** Two deliveries with byte-identical bodies inside an hour are treated as one, for example the same event sent by two webhooks to one address.
- **A delivery counts as accepted when the signature passes**, before Automate's own checks. A delivery to an automation that is not published (HTTP 409) or with invalid JSON (422) cannot be redelivered for an hour.
- **Rate limit:** Automate's per-automation rate limit is applied before authentication, so a flood against a known webhook address can make GitHub's real deliveries get 429, and GitHub does not retry.
- **Payload limit:** Automate's own webhook payload limit (1 MiB by default) applies before the 25 MiB cap here, so the cap only matters if an operator raises it.
- **`X-GitHub-Event` is not signed.** Someone holding one signed body could relabel its event type. Fields are read by event shape, so the impact is small.
- **Outputs are only as trustworthy as the trigger's authenticator.** The action can be pointed at a trigger with no signature check, and then anyone who can reach the address can set every output.
- The step's recorded input holds the body and the other headers (the delivery id, the event name and your hosting provider's headers). The body can hold names, emails and issue text. Keep run records as private as you would the repository.

## Coalescing

Coalescing is **off by default**. Set a connection's **Coalesce seconds** above 0 and the two dispatch actions wait that long after the last identical request, then dispatch once. Use it for a bulk publish that would otherwise start 50 builds.

- **Only identical requests merge.** The window is per connection and per target: repository, workflow or event, ref and the exact inputs or payload. A bound input such as the page name makes every page its own batch.
- **There is no run id.** A queued or joined step returns `Status` and `BatchId` only. If you need `Get GitHub workflow run`, use a connection with Coalesce seconds 0.
- **Failures after the step finished are only in the log.** The step already reported success. A failing dispatch is logged at Warning with a category and the batch id. Only temporary failures (service unavailable) are retried, at 5 s and 30 s. A dispatch is not idempotent, and rate limits are never hammered.
- **A crash loses a pending batch.** In memory only. The next publish triggers again. On a clean shutdown a pending batch is sent once.
- **Load-balanced back offices:** each server coalesces by itself, so N servers can send up to N dispatches per window.
- The window is per connection, so one connection cannot do both a coalesced rebuild and a dispatch-then-check. Make two connections with the same credential name.

## Dedupe

Create GitHub issue and Add GitHub issue comment take an optional **Dedupe key**. A repeat of the same key for the same connection, repository (and issue) within the window (10 minutes by default) returns the earlier issue or comment with `Duplicate` set, instead of posting again. Steps that run **at the same time** with one key wait for the first and return its result. A failed call is forgotten, so a retry posts.

It is in memory and best effort: a restart forgets it, and each server has its own. The key is not written to GitHub. If a binding gives an empty key, no dedupe happens and the step log says so.

## Errors

A failing step has one of Automate's error categories and a short fixed message. GitHub's own answer is never copied into it.

| Category | When |
|---|---|
| `ConfigurationError` | No credential, no token, an unreadable list, a repository, branch or path not allowed by the credential, or GitHub could not find the repository, workflow or item (404). |
| `Authentication` | GitHub refused the token (401), or the token lacks the permission (403). |
| `Validation` | A bad input, or GitHub rejected the request (422) or reported a conflict (409). |
| `RateLimiting` | 429, or a 403 that is a rate limit. The message includes the wait when GitHub gave one. |
| `ServiceUnavailable`, `Timeout` | GitHub or the network was not reachable, or did not answer in time. |
| `InvalidResponse` | GitHub's answer could not be understood, or was a redirect (never followed). |

GitHub limits content-creating requests (about 80 a minute and 500 an hour per token). Use coalescing and dedupe keys rather than retrying.

## Optional configuration

Section `Umbraco:Automate:GitHub`:

| Key | Default | Notes |
|---|---|---|
| `TimeoutSeconds` | 15 | Per request. 1 to 300. |
| `MaxFileBytes` | 1048576 | The largest file *Create or update file* sends. Up to 10 MB. |
| `MaxDispatchInputs` | 25 | Workflow inputs per dispatch. 1 to 25. |
| `MaxPayloadBytes` | 65535 | Largest repository dispatch payload. 1 to 65,535. |
| `DedupeWindowMinutes` | 10 | 1 to 1,440. |

## Security

See `SECURITY.md` for what the package protects, what it does not, and how to rotate a token.

- Requests go only to `https://api.github.com`, never follow a redirect, and read at most 4 MB of an answer. The package uses Automate's own no-redirect HTTP client. That client is meant to block private and loopback addresses; this has not been proven here, and the host is fixed in code, not set in the backoffice.
- The token is read in one place, only to send a request, and appears in no step setting, output, run record, log line, error message or export. Leak tests cover each failure path through the package's own code. They do not cover the HTTP client's own logging and tracing: request URLs (repository and file paths, never the token) can reach host logs and telemetry.
- **Credential names are site-wide.** Anyone who can create an Automate connection can use any configured credential by name, within that credential's allow-list. Give each token only what you are happy for them to use.
- An action refuses a repository that is not on the credential's list before it sends anything, including *Get workflow run*.

## Develop

See `CLAUDE.md` for the commands. In short: `bash build/test.sh` runs the tests for every line, and the demo site is under `demo/`.

## Licence

MIT. See `LICENSE`. Security issues: see `SECURITY.md`.
