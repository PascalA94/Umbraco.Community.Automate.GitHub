# Spikes

Results of the M0 spikes (design section 10). Tags: **[verified]** read or run in a session; **[unverified]** recalled or inferred; **[DATED]** true on the date shown and likely to move.

## S0: gap check and naming (2026-11-30)

- **Gap:** no Automate connector for GitHub turned up on NuGet, GitHub or the Umbraco docs in three searches (a broad Automate add-on search, a targeted NuGet and GitHub search, and one by action name). Existing add-ons are Slack, Forms, Commerce, Engage, Workflow, Deploy and AI (official), and ClickUp, Salesforce, Cloudflare, Google Sheets, DevTo, Mastodon, Manual Trigger Input and Redirects (community). Result: **go** [verified for the searches run, DATED; absence of results is not proof of absence].
- **Naming:** GitHub's logo and trademark pages allow saying a product integrates with GitHub, and forbid using GitHub's name or logo in a way that suggests GitHub made or endorses the product, or using a GitHub logo as the product's icon [verified, GitHub logo policy and trademark policy pages]. No GitHub rule on the exact pattern "X for GitHub" was found. Decision: the package ID stays `Umbraco.Community.Automate.GitHub` (descriptive, "Community" in the ID); the Marketplace and README title is **"GitHub connector for Umbraco Automate (community)"**, the README says plainly that it is not made or endorsed by GitHub or Umbraco HQ, and the package icon is our own artwork, never a GitHub logo.

## S1: credential isolation (2026-11-30)

The verbatim isolation suite and conformance suite from `credential-helper-1.0.3` pass on lines 17, 18 and 19 (61 unit tests per line, run with `bash build/test.sh`), and `build/check-contract-copy.sh` confirms the store and suites match the frozen tag and its published hash [verified]. S1 is satisfied for this copy. Result: **go**.

## S2: does `workflow_dispatch` return a run id? (2026-11-30)

- **With the unversioned default API version:** a `POST /repos/{owner}/{repo}/actions/workflows/{workflow}/dispatches` with `ref` and one input returned **204 No Content, no body, no run id** [verified live against the sandbox repository].
- **With `X-GitHub-Api-Version: 2026-03-10`:** the same call returned **200 OK with a JSON body holding `workflow_run_id`, `run_url` and `html_url`** [verified live, same repository]. So the run id is available on the pinned version. An undocumented `return_run_details` body field is not needed (sending `"true"` as a string was rejected as "not a boolean").
- **Consequence:** the client pins `2026-03-10` and reads `workflow_run_id` and `html_url` when present. The dispatch action's run id and URL outputs are optional (null on a 204), so the frozen shape holds either way (design C7). The dispatch-then-check use case works through *Get workflow run*.
- **API versions** [verified live]: `GET /versions` returns `["2026-03-10","2022-11-28"]`. An unversioned request is served with deprecation and sunset headers (`Sunset: 10 Mar 2028`); a request with `X-GitHub-Api-Version: 2026-03-10` is accepted (`X-Github-Api-Version-Selected: 2026-03-10`). GitHub documents no end-of-support date for 2026-03-10 and at least 24 months of support for the version it replaces [verified, GitHub API versions docs].
- **Decision (C9):** the build-time constant is `2026-03-10`, sent as `X-GitHub-Api-Version` on every request. The connection's optional `ApiVersion` may name another supported version. Re-check `GET /versions` before each release.

## S3: secondary limits (2026-11-30)

- GitHub documents at most **80 content-generating requests a minute and 500 an hour** (some endpoints lower); this includes web interface actions, not only the API [verified, GitHub REST rate limits page].
- A secondary limit returns **403 or 429** with a message saying so; there is no way to query its status [verified].
- **`Retry-After`:** when present, do not retry before that many seconds. If it is missing and the primary limit is not exhausted, wait at least a minute and back off exponentially; GitHub does not always send the header for secondary limits [verified, plus a client issue report].
- Primary limit for an authenticated user token is 5,000 requests an hour [unverified, check against the same page when writing the client tests].
- **Consequence for the client:** map both 403 secondary-limit and 429 to the `RateLimited` category, carry `Retry-After` seconds when present (null when absent), and never retry inside the action. The coalescing window from Deploy Hooks keeps bulk publishes to one dispatch.

## S4: Automate 19 (2026-11-30)

Jira and Deploy Hooks both use Automate and CMS `[19.0.0-rc1, 20.0.0)` with `net11.0`; this repo uses the same ranges. `AutomateMajor=19` restores, builds and passes all 61 unit tests and 2 integration tests on the .NET 11 SDK [verified]. Result: **go**.

## S5: webhook delivery through a tunnel (2026-12-07)

Demo on line 18 (the demo's resolved Umbraco and Automate versions were not recorded), a Cloudflare quick tunnel, a webhook on the private sandbox repository for Releases, Workflow runs and Issues, secret of 64 hex characters in user-secrets, automation `Webhook` trigger with the **GitHub webhook secret** authenticator and **Read GitHub webhook event**.

- **Route:** `POST /automate/webhook/{automationId}`, no `/umbraco/` prefix. A GET or an unsigned POST returns 401.
- **Delivery:** all deliveries accepted with 202 and every run completed. `ping` gave `Event=ping` and the repository. One issue gave 1 delivery (`issues opened`), one prerelease gave 3 (`release created`, `prereleased`, `published`) and one workflow run gave 3 (`workflow_run requested`, `in_progress`, `completed`).
- **Headers GitHub sends:** `X-GitHub-Event`, `X-GitHub-Delivery` (hyphenated GUID), `X-GitHub-Hook-Id`, `X-GitHub-Hook-Installation-Target-Id` and `-Type`, `X-Hub-Signature-256` (`sha256=` and 64 hex) **and** the legacy `X-Hub-Signature` (`sha1=` and 40 hex). The tunnel adds `Cf-*` and `X-Forwarded-*`.
- **Defect found and fixed:** the stored run kept `X-Hub-Signature` (SHA-1). The authenticator only listed `X-Hub-Signature-256` in `CredentialHeaderNames`. Both are now listed, with tests. After the fix a search of the demo database finds the SHA-1 value only in the pre-fix `ping` run and no `sha256=` value anywhere [verified].
- **Redeliver:** GitHub reuses the same `X-GitHub-Delivery` on a redelivery (`redelivery: true`, same GUID). The replay guard refused it with 401 ("already accepted"). Decision (Pascal, 2026-12-07): keep the one-hour memory and document it in the README.
- **Replay key:** changed from the delivery id to the body hash after the security review (7 Dec 2026), and a redelivery is still refused for an hour because the body is the same.
- **How Automate passes the headers:** `${ trigger.headers }` reached the action as readable JSON, and the event name was read from `X-GitHub-Event` on every run.
- **Line 17 (7 Dec 2026, after the security fixes):** a fresh line 17 demo (new database, a throwaway API user and workspace), the same tunnel and secret, a new automation with the same trigger, authenticator and action. A ping, an issue, a prerelease and a workflow run gave 9 deliveries, all accepted with 202 and 9 completed runs. The action gave `Parsed` true, `Event` workflow_run, `Action` completed, the repository, sender and workflow name. A search of the run database found no `X-Hub-Signature`, `X-Hub-Signature-256`, `sha1=` or `sha256=` value [verified]. The line 18 demo ran the same build for the 18 results above.
- **Not checked:** line 19 live (it waits for Umbraco 19.0.0 stable), a delivery over Automate's own body limit, what GitHub shows its operator for a 401, and the output fields of every event type on line 17 (only a `workflow_run` run was opened).

## Live gate: Umbraco 17 and 18 (2026-11-30)

Run against a private sandbox repository on a personal account, through a demo site (`demo/`) with Automate's own services: a `community.github.token` connection, then one-step automations for each action, read back from Automate's stored runs and checked on GitHub itself. The driver (`demo/.../LiveGate/LiveGateController.cs`) compiles only with `-p:DemoLive=true`, answers only in Development to loopback callers that send `X-Demo-Live: 1`, and is never part of the package.

Result: **26 of 26 checks pass on Umbraco 17.8.2 with Automate 17.5.1, and 26 of 26 on Umbraco 18.3.2 with Automate 18.5.1** [verified live].

| Area | Checks (each line) |
|---|---|
| Connection | Automate's connection test succeeds; the token is in no message, no stored connection setting and no database file |
| Dispatch workflow | succeeds with `Sent`, run id and a github.com URL; the run exists on GitHub with the input in its title; *Get workflow run* reaches `completed` and `success` |
| Repository dispatch | succeeds; GitHub starts exactly one `repository_dispatch` run |
| Create issue and comment | created once; a repeat with the same dedupe key returns the existing issue or comment (`Duplicate`); GitHub holds exactly one issue (assignee set) and one comment |
| Create or update file | create-only writes the file and returns a 40-character commit sha; a second create-only fails as `Validation`; overwrite replaces it; GitHub holds the right content each time |
| Coalescing | three identical dispatches give `Queued`, `Joined`, `Joined` with one batch id, and GitHub receives exactly one new run |
| Negative cases | repository not on the allow-list (`ConfigurationError`, no request); allowed but missing repository (404, `ConfigurationError`); missing workflow (404, `ConfigurationError`); missing ref (`Validation`); bad workflow name (`Validation`); wrong token (`Authentication`, nothing leaked); unknown run id (404, `ConfigurationError`); no stray runs from any negative case |

Findings:
- A fine-grained token needs **Actions, Contents and Issues set to Read and write** (Metadata read-only). With read-only permissions every write returns 403, which the package reports as "The token does not have permission for this action." (`Authentication`). The README must say this.
- A workspace can only use connections it allows; the demo driver allows each connection it creates.
- The demo's SQLite database needs `Default Timeout=30` on its connection string; without it Automate sometimes fails a run with "database is locked" while saving the previous one. This is a property of the demo database, not of the package.
- Not exercised live (covered by fixtures only): rate-limit responses (429 and secondary-limit 403), a 5xx from GitHub and a network failure.
- The 19 line is built and unit-tested on the 19 release candidate; its live gate is run in plan Task 15 once the 19 line is released.


## Live gate after the review fixes (2026-12-01)

The same gate, with the new settings shapes (key/value rows, run id and issue number as text) and two more checks (a `Sent` dispatch has no batch id; a `.github` path is refused with no request): **27 of 27 on Umbraco 17.8.2 and 27 of 27 on 18.3.2**, each checked on GitHub itself. Moving the demo between lines needs a fresh demo database (the SQLite file cannot be downgraded).
