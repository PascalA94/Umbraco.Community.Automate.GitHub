# GitHub for Umbraco Automate Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Execution is **native, plus a final whole-branch `qa-reviewer` review and a `security-analyst` review** (Task 13). Steps use checkbox (`- [ ]`) syntax for tracking. One milestone per session unless Pascal says otherwise; each milestone ends with a "Milestone commit" block and a "Paused here" note.

**Goal:** Ship `Umbraco.Community.Automate.GitHub` as a stable package on Umbraco Automate 17 and 18 (`17.0.0`, `18.0.0`), then 19 (`19.0.0`) once Umbraco 19.0.0 is stable, then the webhook path as `x.1.0`.

**Architecture:** A plain class library laid out like Deploy Hooks (newest of the family, three lines). The token, the allowed-repository list and later the webhook secret live in package-owned config read only through `GitHubCredentialStore`, a copy of the frozen credential helper (1.0.3). One `IGitHubClient` owns every outbound request to `https://api.github.com`. Actions are thin wrappers that check the allow-list, then call the client. Dispatch coalescing is copied from Deploy Hooks.

**Tech Stack:** .NET 10 (17, 18) and .NET 11 (19), Umbraco.Cms.Core, Umbraco.Automate.Core, xUnit, Umbraco.Automate.Testing, GitHub Actions, gitleaks, osv-scanner, CodeQL.

**Spec:** `docs/design.md` (wins over this plan on intent; decisions D1 to D4 and calls C1 to C10 are settled). Credential spec: the portfolio credential helper contract 1.0.3 (wins where they disagree). Portfolio rules: the portfolio README ("Token rules", "CI and GitHub rules" win over this plan).

**Repo:** the repository root. `SRC` = `src/Umbraco.Community.Automate.GitHub`, `TESTS` = `src/Umbraco.Community.Automate.GitHub.Tests`. **Copy source:** `the Deploy Hooks repository` on `main` (layout, `Directory.Build.props`, `build/*.sh`, workflows, `CredentialHelper`, `CoalescingDispatcher`, architecture and leak tests). Jira repo (`credential-helper-1.0.3` tag) is the canonical helper source.

## Global Constraints

- **Scope of use (Pascal, 2026-11-30):** every test, fixture, demo, screenshot, README example and commit uses Pascal's personal account `PascalA94` and sandbox repos only. No employer, client or other organisation's repository, token, name or data anywhere.
- **Stable only:** no alpha, beta or RC package is ever published. No placeholder package to reserve the ID.
- Aliases, frozen at first release: connection `community.github.token`; actions `community.github.dispatchWorkflow`, `community.github.repositoryDispatch`, `community.github.createIssue`, `community.github.addIssueComment`, `community.github.putFile`, `community.github.getWorkflowRun`. Settings and output property names are frozen too. M2 adds `community.github.signature` and `community.github.readWebhookEvent`.
- One codebase, `AutomateMajor` 17, 18 or 19 (default 18). `eng/lines.txt`: `18`, `17`, `19`. 17 and 18 target `net10.0`; 19 targets `net11.0` (SDK 11.0.100 at `/usr/local/share/dotnet`, not the PATH `dotnet`). Ranges and floors copied from Deploy Hooks' `Directory.Build.props`; CMS floors never below 17.8.2 and 18.3.2. Version `<AutomateMajor>.<PackageMinor>.<PackagePatch>`, first release `0.0`.
- Credentials: store `GitHubCredentialStore`, prefix `Umbraco:Automate:GitHub:Credentials`, enum `GitHubCredentialPart { Token, AllowedRepositories, WebhookSecret }`, folder `SRC/CredentialHelper/`. Only `GitHubClient` and the M2 authenticator call `TryGet`. No token, secret or `Authorization` header in any log, message, output, `Warnings`, `ToString()` or run record. Our exceptions have a null `InnerException`. `CredentialHeaderNames` includes `Authorization` and `X-Hub-Signature-256`.
- Host fixed to `https://api.github.com`, named HTTP client `community.github`, no redirects, SSRF handler kept, `ResponseHeadersRead`, bounded response reads, timeout on the injected `TimeProvider`. `X-GitHub-Api-Version` sent from a build-time constant, never "latest" (C9).
- Every action first runs the allow-list guard (C8): `owner/name`, exact, case-insensitive, no redirect resolution.
- Error categories (stable): `Auth`, `NotFound`, `Validation`, `Conflict`, `RateLimited`, `Upstream`, `NotAllowed`. Messages are scrubbed.
- Options `Umbraco:Automate:GitHub`: `TimeoutSeconds = 15`, `MaxFileBytes = 1048576`, `MaxDispatchInputs = 25`, `MaxPayloadBytes = 65536`, `DedupeWindowMinutes = 10`, plus the coalescing window settings copied from Deploy Hooks.
- No static mutable state (dispatcher map and dedupe cache are instance fields). No views, controllers or editors (reflection test).
- CI: PRs run build and tests at floor and latest on each line, gitleaks, osv-scanner, check-vulnerable, CodeQL; no e2e or SQL Server on PRs; `release-checks.yml` is `workflow_dispatch` only. Repo public before the first CI push. Fake test secrets carry `// gitleaks:allow`.
- `docs/` holds only `design.md`, `plan.md`, `spikes.md`. No local filesystem paths in tracked files. Reviews stay in the workspace.
- **Claude never commits, pushes, tags or publishes.** Every commit is a "Checkpoint (Pascal commits)" with no AI attribution.

## Review Focus

1. **A repository not on the allow-list** (wrong case is allowed; `owner/name/extra`, `owner/../x`, empty, a look-alike owner are not) fails before any request. Test: Task 4 `AllowList_Theory`.
2. **A bulk publish of 50 pages** gives one dispatch, not 50. Test: Task 7 `FiftyEnqueues_InWindow_SendOnce`.
3. **`putFile` with a hostile path** (the portfolio notes, absolute, `.git/config`, control characters) or content over `MaxFileBytes`, and overwrite never defaulting on. Test: Task 9 `PutFile_HostilePaths_Rejected`, `PutFile_DefaultsToCreateOnly`.
4. **A 401, 403 or 404 body that echoes the token** or an `Authorization` header in an exception. Test: Task 11 `Errors_NeverContainToken`.
5. **A rate-limited response** (429, or 403 with `Retry-After`) gives `RateLimited`, with no retry loop. Test: Task 5 `RateLimit_MapsAndDoesNotRetry`.

---

## Milestone M0: repo, spikes, credential helper

### Task 1: Scaffold the repo with CI and gitleaks

**Files:** everything at the repo root and `build/` copied from Deploy Hooks `main` with package values changed: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `NuGet.config`, `.gitignore`, `LICENSE` (MIT), `.slnx`, `SRC/*.csproj`, `SRC/GitHubAssemblyMarker.cs`, `TESTS/*.csproj`, `TESTS/ScaffoldTests.cs`, `eng/lines.txt`, `build/*.sh`, `osv-scanner.toml`, `.github/workflows/{build,publish,release-checks}.yml`, `.github/REPO-SETUP.md`, `dependabot.yml`.

- [ ] **Step 1 (Pascal):** create the empty **public** repo `PascalA94/Umbraco.Community.Automate.GitHub`. About: description, topics `umbraco`, `umbracopackage`, `dotnet`, `automate`, `github`. Create a private sandbox repo `PascalA94/automate-github-sandbox` with a workflow that accepts `workflow_dispatch` (with one string input) and `repository_dispatch`.
- [ ] **Step 2:** clone the repo, copy `design.md` and `plan.md` into `docs/` (after the local-path grep prints nothing), start `docs/spikes.md`. Expected: `ls docs` shows exactly `design.md plan.md spikes.md`.
- [ ] **Step 3:** copy the build files; set package ID, aliases prefix, tags (`umbraco`, `umbraco-marketplace`, `umbracopackage`, `umbraco-automate`, `automate`, `github`); keep `eng/lines.txt` as `18`, `17`, `19`.
- [ ] **Step 4:** write `ScaffoldTests.Assembly_IsBuiltForTheSelectedAutomateMajor` (asserts `AssemblyMetadata("AutomateMajor")` equals the selected line). Run `bash build/test.sh`. Expected: FAIL until `GitHubAssemblyMarker` exists, then PASS on all three lines.
- [ ] **Step 5 (Pascal):** push a branch, open a PR. Expected: all checks green on every line. Add the branch ruleset requiring them; set up the `nuget` environment with a reviewer and Trusted Publishing later (Task 14).
- [ ] **Checkpoint (Pascal commits):** `chore: scaffold with 17, 18 and 19 lines, CI and gitleaks`

### Task 2: Spikes S0, S2, S3, S4

**Files:** `docs/spikes.md`.

- [ ] **Step 1 (S0):** search NuGet, GitHub and the Marketplace again for an existing GitHub connector for Automate; read GitHub's trademark guidance for the package title. Record the result and the title decision. If a strong existing connector appears, STOP and tell Pascal.
- [ ] **Step 2 (S2, needs Pascal's token):** against the sandbox repo, send `workflow_dispatch` with a throwaway call and record whether a run id comes back. Record the response shape. (Pascal enters the token in user-secrets; never print it.)
- [ ] **Step 3 (S3):** read GitHub's rate-limit and secondary-limit docs; record the numbers for issue, comment and commit creation and `Retry-After` behaviour.
- [ ] **Step 4 (S4):** diff Deploy Hooks' and Jira's `Directory.Build.props` for line 19; confirm both agree, then confirm `AutomateMajor=19` restores and builds with the .NET 11 SDK. Expected: green restore on all three lines.
- [ ] **Checkpoint (Pascal commits):** `docs: spikes S0, S2, S3, S4`

### Task 3: Credential helper copy and conformance suites

**Files:** `SRC/CredentialHelper/GitHubCredentialStore.cs` (copied), `GitHubCredentialPart.cs`, `TESTS/CredentialHelperContract/*` (verbatim), `build/check-contract-copy.sh` pointed at tag `credential-helper-1.0.3`.

**Interfaces:** Produces `GitHubCredentialStore : ICredentialStore<GitHubCredentialPart>` and its startup check.

- [ ] **Step 1:** confirm the contract says Frozen at 1.0.3 and `git -C the Jira repository rev-parse credential-helper-1.0.3` prints a commit. If not, stop.
- [ ] **Step 2:** copy the store and the contract suites; fill only the `@@Placeholder@@` values (prefix, enum, namespace). Run the contract suites. Expected: PASS on all lines, and `check-contract-copy.sh` exits 0 (hash matches).
- [ ] **Step 3 (S1):** copy Jira's and Deploy Hooks' isolation suite as `CredentialIsolationTests` for GitHub (a step cannot read the credential or send it elsewhere). Expected: PASS. If it fails, STOP and bring it to Pascal (design C10).
- [ ] **Checkpoint (Pascal commits):** `feat: credential store and isolation suites`

**M0 gate:** S0 to S4 recorded, S1 passing. Pascal reviews `docs/spikes.md`.

---

## Milestone M1: six actions, stable 17.0.0 and 18.0.0

### Task 4: Options, repository reference, allow-list guard, error types

**Files:** `SRC/GitHubOptions.cs`, `SRC/RepositoryRef.cs`, `SRC/AllowedRepositoryGuard.cs`, `SRC/GitHubException.cs`, `SRC/GitHubErrorCategory.cs`, `TESTS/AllowListTests.cs`.

**Interfaces:** Produces `readonly record struct RepositoryRef(string Owner, string Name)` with `static bool TryParse(string value, out RepositoryRef repo)`; `AllowedRepositoryGuard.Check(string credentialName, RepositoryRef repo)` throws `GitHubException` with category `NotAllowed`; `GitHubException(GitHubErrorCategory category, string message)` with null `InnerException`.

- [ ] **Step 1:** write `AllowList_Theory` (Review Focus 1): allowed, case variants allowed; `a/b/c`, `a/../b`, empty, whitespace, `a/`, `/b`, look-alike owner all rejected. Run, expect FAIL.
- [ ] **Step 2:** implement the types above; `GitHubOptions` with the defaults in Global Constraints. Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: options, allow-list guard and error types`

### Task 5: The client

**Files:** `SRC/Client/IGitHubClient.cs`, `GitHubClient.cs`, `GitHubResponseHandler.cs`, `TESTS/Client/*` with recorded-style fixtures.

**Interfaces:** Consumes Tasks 3 and 4. Produces `IGitHubClient` with `DispatchWorkflowAsync(RepositoryRef repo, string workflow, string gitRef, IReadOnlyDictionary<string,string> inputs, CancellationToken ct) : Task<DispatchResult>`, `RepositoryDispatchAsync(RepositoryRef repo, string eventType, string clientPayloadJson, CancellationToken ct) : Task`, `CreateIssueAsync(...) : Task<IssueResult>`, `AddCommentAsync(...) : Task<CommentResult>`, `PutFileAsync(...) : Task<FileResult>`, `GetWorkflowRunAsync(RepositoryRef repo, long runId, CancellationToken ct) : Task<RunResult>`; each takes the credential name first. `DispatchResult(long? RunId, string? RunUrl)`.

- [ ] **Step 1:** write `RateLimit_MapsAndDoesNotRetry` (Review Focus 5) and one mapping test per category (401 to `Auth`, 404 to `NotFound`, 422 to `Validation`, 409 to `Conflict`, 5xx to `Upstream`). Run, expect FAIL.
- [ ] **Step 2:** implement client and handler: bearer auth read via `TryGet`, `X-GitHub-Api-Version` constant, `Accept: application/vnd.github+json`, no redirects, bounded reads, size caps. Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: GitHub client and error mapping`

### Task 6: Connection type and Test connection

**Files:** `SRC/Connections/GitHubConnection.cs`, `TESTS/ConnectionTests.cs`.

- [ ] **Step 1:** write tests: unknown credential name is a clear error; an empty allow-list refuses to save; Test connection calls `GET /repos/{owner}/{name}` for the first allowed repo only. Run, expect FAIL.
- [ ] **Step 2:** implement `community.github.token` (credential name, optional `ApiVersion` pin per C9, no secrets in settings). Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: GitHub connection and test connection`

### Task 7: Dispatch actions with coalescing

**Files:** `SRC/Actions/DispatchWorkflowAction.cs`, `RepositoryDispatchAction.cs`, `SRC/Coalescing/CoalescingDispatcher.cs` (copied from Deploy Hooks), tests including `CoalescingDispatcherTests`.

- [ ] **Step 1:** write `FiftyEnqueues_InWindow_SendOnce` (Review Focus 2), `Trickle_FiresAtCeiling`, `EnqueueDuringSend_StartsNewBatch`, and `DispatchWorkflow_RunIdNull_WhenGitHubReturnsNone` (C7). Run, expect FAIL.
- [ ] **Step 2:** implement both actions (key: connection plus repo plus workflow or event type; inputs over `MaxDispatchInputs` fail as `Validation`; payload over `MaxPayloadBytes` fails). Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: dispatch workflow and repository dispatch`

### Task 8: Create issue and Add issue comment with dedupe

**Files:** `SRC/Actions/CreateIssueAction.cs`, `AddIssueCommentAction.cs`, `SRC/Dedupe/DedupeCache.cs`, tests.

**Interfaces:** Produces `DedupeCache.TryGetExisting(string scopeKey, out string resultJson)` and `Remember(string scopeKey, string resultJson)`, instance state, window from `DedupeWindowMinutes`.

- [ ] **Step 1:** write `CreateIssue_SameDedupeKey_ReturnsExistingNotError`, `CreateIssue_NoKey_NeverDedupes`, `Dedupe_WindowExpires` (fake `TimeProvider`). Run, expect FAIL.
- [ ] **Step 2:** implement per C6 (in-memory, best effort, nothing written into bodies). Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: create issue and comment with dedupe`

### Task 9: Create or update file

**Files:** `SRC/Actions/PutFileAction.cs`, `SRC/PathRules.cs`, tests.

- [ ] **Step 1:** write `PutFile_HostilePaths_Rejected`, `PutFile_DefaultsToCreateOnly`, `PutFile_OverMaxBytes_Rejected`, `PutFile_Overwrite_UsesCurrentSha`, `PutFile_ShaConflict_MapsToConflict`. Run, expect FAIL.
- [ ] **Step 2:** implement: writes only to the branch given in the input, never force, create-only unless mode is overwrite, content over `MaxFileBytes` fails. Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: create or update file`

### Task 10: Get workflow run

**Files:** `SRC/Actions/GetWorkflowRunAction.cs`, tests.

- [ ] **Step 1:** write `GetRun_ReturnsStatusConclusionUrl` and `GetRun_RepoNotAllowed_FailsBeforeRequest`. Run, expect FAIL.
- [ ] **Step 2:** implement. Run, expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: get workflow run`

### Task 11: Isolation, leak and architecture tests

**Files:** `TESTS/ArchitectureTests.cs`, `TESTS/LeakTests.cs`.

- [ ] **Step 1:** write `Errors_NeverContainToken` (Review Focus 4: a fake token string appears in no exception, message, output, `Warnings`, log or `ToString()` across every action and error path), reflection tests (no views, controllers, editors; no static mutable fields; only `GitHubClient` calls `TryGet`). Run, expect FAIL where a path leaks.
- [ ] **Step 2:** fix any leak. Run the whole suite on all three lines with `bash build/test.sh`. Expected: PASS.
- [ ] **Checkpoint (Pascal commits):** `test: leak, isolation and architecture suites`

### Task 12: Demo site and live gate (17 and 18)

**Files:** `demo/Umbraco.Community.Automate.GitHub.DemoSite/*`, `tests/e2e/*`, `docs/spikes.md` (live-gate results).

- [ ] **Step 1:** build the demo site like Deploy Hooks' (HTTPS only, user-secrets, a separate database per line, fictional content). Never commit the demo's `appsettings.json` rewrites.
- [ ] **Step 2 (Pascal):** put the sandbox token and allow-list in user-secrets (`Umbraco:Automate:GitHub:Credentials:sandbox:*`).
- [ ] **Step 3:** live-check every action on 17 and on 18: dispatch a workflow and see it run, repository dispatch, create issue, comment, put file (create, then overwrite), get run; plus negative cases (wrong token, repo not on the list, repo not found). Record in `docs/spikes.md`. Retake no screenshot until the demo is clean.
- [ ] **Checkpoint (Pascal commits):** `test: live gate on 17 and 18`

**M1 gate:** all six actions live-verified on 17 and 18. Design freeze review of every alias, setting and output name, with Pascal.

### Task 13: Reviews

- [ ] **Step 1:** a fresh-context `qa-reviewer` (model sonnet) on the whole branch diff plus the files it touches.
- [ ] **Step 2:** a `security-analyst` (model opus) on the credential handling, the allow-list, the client, `putFile` and the error paths. A Critical finding or a "Pascal decides" gate: STOP and ask.
- [ ] **Step 3:** fix findings; re-run `bash build/test.sh`, `bash build/check-vulnerable.sh`, `gitleaks dir . --redact`, `actionlint`. Expected: all clean.

### Task 14: README, SECURITY.md, Marketplace, release workflow, release

**Files:** `README.md`, `SECURITY.md`, `umbraco-marketplace.json`, `assets/icon.png` and `icon.svg`, `assets/screenshots/*`, `CHANGELOG.md`, `.github/workflows/publish.yml`.

- [ ] **Step 1:** README: what it is, install, compatibility table (17, 18 now; 19 after Umbraco 19.0.0 stable), the token and allow-list setup, a warning that `putFile` sends content into a repository, the personal-token custody notes, status "live-verified on 17 and 18". Absolute raw image URLs only.
- [ ] **Step 2:** Marketplace JSON with title, description and captions in UK English, no en or em dashes; screenshots from the demo, fictional data, 1400 px wide.
- [ ] **Step 3:** `build/check-release-version.sh release/0.0` exits 0; `publish.yml` packs 17 and 18 from tag `release/0.0` and refuses anything else.
- [ ] **Step 4 (Pascal):** run **Release checks** by hand on the release branch; squash-merge; set up the `nuget` environment and Trusted Publishing; tag `release/0.0`; `gh release create` per line with the 18 line as Latest; check the Marketplace listing.
- [ ] **Milestone commit:** `docs: README, Marketplace and release` (one block, Pascal runs it).

---

## Milestone M1b: the 19 line

### Task 15: 19 build and hold

- [ ] **Step 1:** run `bash build/test.sh 19` and the live gate against the Umbraco 19 release candidate and the Automate 19 build. Record in `docs/spikes.md`. Nothing is published.
- [ ] **Step 2 (when Umbraco 19.0.0 is stable, Pascal says go):** raise the 19 floors to stable, re-run the gate on 19.0.0, run Release checks, tag `release/19.0.0` (packs line 19 only), `gh release create` for the 19 line (not Latest), update README compatibility.
- [ ] **Checkpoint (Pascal commits):** `chore: release 19.0.0`

---

## Milestone M2: webhook path, minors 17.1.0, 18.1.0 and 19.1.0

### Task 16: Spike S5 and the signature authenticator

**Files:** `docs/spikes.md`, `SRC/Webhooks/GitHubSignatureAuthenticator.cs`, tests.

**Interfaces:** Produces authenticator `community.github.signature`: HMAC-SHA256 over the raw body against `X-Hub-Signature-256`, constant-time compare, replay guard keyed on the signed body hash per automation (not the delivery id, which the HMAC does not cover), body size cap, secret read via the store (`WebhookSecret`).

- [ ] **Step 1 (S5, Pascal):** point a webhook on the sandbox repo at a tunnel to the demo site; send a `ping` and a `release`; record the headers and shapes in `docs/spikes.md`.
- [ ] **Step 2:** write `Signature_Valid_Accepted`, `Signature_WrongSecret_Rejected`, `Signature_BodyTampered_Rejected`, `Replay_SameDelivery_Rejected` (the same signed body), `Replay_SameBodyDifferentDelivery_Rejected`, `Body_OverCap_Rejected`. Run, expect FAIL. Implement. Expect PASS.
- [ ] **Checkpoint (Pascal commits):** `feat: GitHub webhook signature authenticator`

### Task 17: Read GitHub webhook event, M2 review and release

**Files:** `SRC/Actions/ReadWebhookEventAction.cs`, tests, README additions.

- [ ] **Step 1:** write tests for `release`, `workflow_run`, `issues` and `ping` payloads into typed outputs, and an unknown event giving a safe empty result. Run, expect FAIL. Implement. Expect PASS.
- [ ] **Step 2:** live-check through the tunnel on 17 and 18; security-analyst review of the M2 diff; Release checks; Pascal tags `release/1.0` (17.1.0, 18.1.0) and later `release/19.1.0`.
- [ ] **Milestone commit:** `feat: webhook path (17.1.0, 18.1.0)`

---

## Pascal's list (summary)

Create the public repo and the sandbox repo (Task 1); enter the token in user-secrets (Tasks 2, 12); run each Milestone commit block; first CI run, rulesets, `nuget` environment and Trusted Publishing; tag `release/0.0`; hold the 19 line until Umbraco 19.0.0 is stable, then say go; the tunnel for the M2 live check; the Marketplace listing.

## Self-review

- **Spec coverage:** six actions (Tasks 7 to 10), connection (6), allow-list C4 and C8 (4), dedupe C6 (8), run id C7 (5, 7), API version C9 (5), S1 stop C10 (3), lines and floors (1, 15), release scheme and 19 hold (14, 15), M2 (16, 17), scope of use (Global Constraints, 12), stable only (Global Constraints, 14).
- **Types:** `RepositoryRef`, `AllowedRepositoryGuard`, `GitHubException`, `GitHubErrorCategory`, `IGitHubClient` and its results are defined in Tasks 4 and 5 and used unchanged in 6 to 10.
- **Proportion:** the plan is the decisions the builder cannot make alone; bodies are left to the builder.

## Build rulings (M1 core, 2026-11-30)

Decisions taken while building Tasks 4 to 11, where the plan or design left a choice or turned out wrong:

1. **Error categories:** the package uses Automate's own `StepRunErrorCategory` (Authentication, ConfigurationError, Validation, RateLimiting, ServiceUnavailable, Timeout, InvalidResponse) directly, as Jira and Deploy Hooks do, instead of a second enum. Not found and not allowed map to ConfigurationError, conflict and invalid input to Validation.
2. **API version and run id (spike S2, corrected):** with `X-GitHub-Api-Version: 2026-03-10` workflow dispatch returns 200 with `workflow_run_id`, `run_url` and `html_url`; only the old default version returns 204. The client pins `2026-03-10` and the dispatch outputs `RunId` and `RunUrl` are populated, still optional in the frozen shape.
3. **Connection settings:** the optional `ApiVersion` field is left out of the first stable release (adding a field later is additive). Credential name, coalesce seconds and maximum wait seconds remain.
4. **Dispatcher:** trimmed to what GitHub needs (no paths or tags). The coalescing key includes the repository, target and a hash of the inputs or payload, so only identical requests merge. It retries only `ServiceUnavailable` (5 s and 30 s): a timeout may have succeeded and a dispatch is not idempotent, and a rate limit must not be hammered.
5. **Client shape:** failures are thrown as `GitHubException` (fixed message, null inner) rather than returned as values; `Preflight` (no network) lets coalesced dispatches fail in the step, and `CheckConnectionAsync` serves Test connection. The client is the only `TryGet` caller; the allow-list is checked after reading `AllowedRepositories` and before any request.
6. **Bug caught by a test:** `$` in a .NET regex matches before a trailing newline, so `owner/name\n` passed; the repository and path patterns use `\z`.
7. **Architecture test scope:** the static-field scan covers only this package's namespaces and skips compiler-generated lambda caches and the injected OpenAPI helper types.

## Build rulings (whole-branch reviews, 2026-12-01)

Two fresh-context reviews (security and QA) of the first build led to one fix pass. Decisions taken:

1. **Response bound:** 4 MB, read in chunks, instead of 64 KB. GitHub echoes a whole issue or comment body and returns a file as base64, so 64 KB failed real successes (the issue existed but the step reported failure and a retry posted again). An overwrite whose existing file has no readable sha now fails with a clear message instead of sending a PUT without it.
2. **Dedupe reserves the key** before the request, so runs that overlap wait for the first. The key is a SHA-256 over kind, connection, credential, repository and the author's key. A failed call is forgotten.
3. **putFile limits:** always refuse a `.github` first segment; optional per-credential `AllowedBranches` and `AllowedPathPrefixes`; Repository and Branch take no bindings.
4. **Coalescing default 0:** dispatch at once and return the run id; coalescing is opt-in. A per-step override can follow as a non-breaking minor.
5. **Issue number and run id are text,** parsed and checked by the package, because an empty binding made Automate fail with a vague "Failed to resolve model" before the action ran.
6. **Inputs and client payload are key/value rows,** using Automate's key/value editor (public on 17.5.1, 18.5.1 and 19.0.0-rc1). A bound value is always one value, so content cannot add or replace an input; duplicate names are refused. The payload is limited to GitHub's 10 top-level properties and is text values only in the first release.
7. **Tokens are trimmed** and anything else not plain ASCII is a configuration error, never a raw exception from the header code.
8. **Result URLs** must be plain https github.com, no user info or port, inside the repository the request named. The coalescing key uses the full SHA-256. Options have upper bounds. `BatchId` is null when the status is Sent.
9. **Release workflow** refuses a tag with a prerelease suffix (stable only, D4). CI proves a normal demo build has no `LiveGateController`; the live-gate driver checks the credential name against the name rule.
10. **Kept as is, with the reason:** `GitHubCredentialPart` stays public (the contract suites need it as a type argument). Fail-open of the save-time name guard stays (a changed Automate internal must not block every connection save), and is now pinned by a test that fails if the member disappears.

Deferred (minor): serialise or retry concurrent `putFile` calls to one branch (a conflict returns a Validation error the author can retry); retry only 502, 503 and 504 for dispatches (a dropped connection can repeat a dispatch GitHub already accepted, rarely); allow spaces and non-ASCII in paths and refs; allow `_` in owner names (Enterprise Managed User logins, not confirmed from GitHub's docs); replace the two fixed real-time waits in tests with signals; narrow the credential store to a `TryGetWebhookSecret` method so the architecture test can pin the part (L2); log a missing or short webhook secret once per credential name per interval instead of on every unsigned request (L3).
