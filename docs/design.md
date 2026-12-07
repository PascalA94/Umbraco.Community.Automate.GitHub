# Design: GitHub for Umbraco Automate

| | |
|---|---|
| Package | `Umbraco.Community.Automate.GitHub` |
| Owner | Pascal Meyer (`PascalA94`) |
| Alias prefix | `community.github.` (frozen at first release) |
| Size | M, about 8 to 10 h agent time plus 2 to 3 h of Pascal's time (first CI run, live checks, releases) |
| Lines | 17, 18 and 19, one codebase with an `AutomateMajor=17\|18\|19` switch (as Jira and Deploy Hooks) |
| Release | **Stable only.** No alpha, beta or release candidate packages |
| Status | Draft design, 2026-11-30. Nothing built |
| Inputs | the portfolio README (Token rules, CI and GitHub rules), the portfolio credential helper contract (1.0.3, Frozen), the portfolio notes, the portfolio notes, the portfolio notes |

Tags: **[verified]** read or fetched in a session; **[unverified]** recalled or inferred, check while building; **[DATED]** true on 2026-11-30 and likely to move.

---

## 1. Intent and why

Let an Umbraco Automate automation act on GitHub, so a content event in Umbraco starts work in a repository: rebuild a site, open an issue, commit a file.

Why: Pascal wants to get more involved in the Umbraco community and owns every package personally. No GitHub connector for Automate exists today [unverified: a broad NuGet and web search on 2026-11-30 found none; a targeted gap check is spike S0]. Official add-ons cover Slack, Forms, Commerce, Engage, Workflow and AI; community ones cover ClickUp, Salesforce, Cloudflare, Google Sheets, DevTo and Mastodon [verified, search results]. The build is cheap because Jira, Teams and Deploy Hooks already settled the pattern, the credential helper and the CI rules.

## 2. Goals, non-goals and anti-goals

**Goals**
- Six actions and one connection type in the first stable release (M1, section 5).
- A GitHub webhook trigger path with signature checking, as a later milestone (M2, section 5).
- Live-verified on Umbraco and Automate 17 and 18 before the first release, and on 19 before the 19 line is released.
- Same security posture as Jira and Teams: package-owned credentials, no redirects, bounded reads, scrubbed messages.

**Non-goals (first stable)**
- GitHub Apps and OAuth apps. Auth is a fine-grained personal access token (decision D2).
- GitHub Enterprise Server or any host other than `api.github.com`. It cannot be tested from a personal account, and an unverified feature should not ship in a stable package. Keep `IGitHubClient` an interface so it can be added later.
- Projects (v2, GraphQL), create pull request, create release, commit statuses, discussions. They are small additive minors if someone asks.
- A general GitHub client. The package serves the content-event use cases in section 3.

**Anti-goals (a failure even if it technically works)**
- Anything that makes it easy to leak a token into an Automate run record, a log, an exception message or a step's output.
- Anything that lets an Automate author send the token to a host other than GitHub.
- Content leaving Umbraco for a repository without the author clearly choosing it (the commit action).

## 3. Use cases

1. **Publish, then rebuild.** A Content Published trigger runs *Dispatch workflow* so a GitHub Actions workflow builds or deploys the site. Bulk publishes coalesce into one run, as in Deploy Hooks.
2. **Raise an issue.** A form submission, an unpublish or a failed automation opens a GitHub issue (*Create issue*), and later steps add comments (*Add issue comment*).
3. **Content as files.** Publishing a page commits it to a repository as JSON or markdown (*Create or update file*), giving a Git history, a backup or a docs-site feed.
4. **Dispatch and check.** Dispatch a workflow, then read its result (*Get workflow run*) before the automation continues.
5. **(M2) GitHub tells Umbraco.** A release is published, a workflow finishes or fails, or an issue changes, and an automation reacts (publish a changelog page, purge a cache, notify Slack or Teams).

## 4. Constraints

**Scope of use (Pascal, 2026-11-30).** All development, testing, demos, screenshots, README examples and docs use Pascal's personal GitHub account (`PascalA94`) and throwaway sandbox repositories only. No employer, client or other organisation's repository, token, name or data appears anywhere: in tests, fixtures, the demo site, examples or commit history. The package itself is generic and cannot restrict other people's use.

**Umbraco and Automate lines** (same scheme as Jira and Deploy Hooks)
- 17: CMS `[17.8.2, 18.0.0)`, `Umbraco.Automate.Core [17.5.1, 18.0.0)`, `net10.0`.
- 18: CMS `[18.3.2, 19.0.0)`, `Umbraco.Automate.Core [18.5.1, 19.0.0)`, `net10.0`.
- 19: target `net11.0` (SDK 11.0.100 at `/usr/local/share/dotnet`, not the PATH `dotnet`). An Automate 19 build exists: Jira and Deploy Hooks both released `19.0.0-rc.1` on 2026-11-18 against it [verified, workspace notes]. Copy the exact package names and ranges from `Directory.Build.props` in those two repos (cross-check in S4). The 19 line is therefore buildable now; S4 confirms rather than gates it.
- CMS floors are never lowered and never below the GHSA-348f patch levels (17.8.2, 18.3.2). Ranges are closed at both ends (the `-alpha` upper bound trick keeps next-major prereleases out).
- Version numbers: `17.0.0`, `18.0.0` and `19.0.0` at first release, minors in lockstep for 17 and 18.

**Secrets**
- Credentials live in config under `Umbraco:Automate:GitHub:Credentials:{name}:*`, outside Automate's `AllowedConfigurationKeyPrefixes`, through the frozen credential helper (1.0.3, consumer number four). The helper's version predicates already cover 19 (widened in 1.0.3).
- The token and the webhook secret never appear in chat, logs, fixtures, screenshots or the repo. Pascal creates the token and enters it in user-secrets or env vars. Fake test secrets carry `// gitleaks:allow`.
- `CredentialHeaderNames` includes `Authorization` and `X-Hub-Signature-256` so neither reaches run records.

**GitHub API** [unverified, confirm in S0 and S1]
- Fine-grained personal access tokens are scoped per repository and expire; Pascal's test token is limited to one sandbox repository, with Actions, Issues and Contents write only, and a short expiry.
- Primary limit about 5,000 requests an hour per user token; secondary limits on content creation (issues, comments, commits) apply and responses carry `Retry-After`. Honour them, never retry blindly.
- `workflow_dispatch` returns 204 with no run id on older API versions; whether it now returns one is spike S2.
- Create or update file needs the current blob `sha` to update; conflicts return 409 or 422.

## 5. Approaches considered

**Auth**
- **A. Fine-grained personal access token.** Simple, scoped to chosen repositories, expiring. Same custody model as Jira. **Chosen (D2).**
- B. GitHub App with installation tokens. Strongest security, but needs a signing key and heavier setup. A possible later addition, not the first release.
- C. OAuth app. User-level and broad scopes. Rejected.

**Scope and shape**
- One package, two milestones (**chosen**). M1 is the six actions. M2 is the webhook trigger path. M1 ships as the stable first release; M2 follows as a minor (`17.1.0`, `18.1.0`) because new aliases are additive and the no-breaking-change rule is not touched.
- All in one release. About a third more work and a security review plus a tunnel-based live check before anything ships. Rejected: it delays the actions for the riskier half.
- Actions only, never webhooks. Rejected: the GitHub-to-Umbraco direction is the real differentiator.

## 6. Decisions already made (Pascal, 2026-11-30)

- **D1** Build GitHub only. Azure DevOps is not part of this package or this plan.
- **D2** Scope is Pascal's personal account and sandbox repos only (section 4).
- **D3** Lines 17, 18 and 19, aligned with the Umbraco versions.
- **D4** Stable release only, no alpha, beta or RC packages.

**My calls** (reasoned, Pascal can overrule)
- **C1** The 19 line is built and verified now against the 19 release candidate, but **published only after Umbraco 19.0.0 is stable** (planned December 2026). A stable package cannot honestly floor on an RC; it ships as `19.0.0` once the floor can be `19.0.0`. 17 and 18 ship first.
- **C2** No placeholder or alpha package to reserve the ID (Jira did). That follows D4; the risk (someone takes the ID) is low and accepted. The stable `17.0.0` and `18.0.0` reserve it.
- **C3** GitHub Enterprise Server is out (section 2), a change from my earlier suggestion of a base URL setting.
- **C4** Every credential requires an `AllowedRepositories` list (`owner/name`). An action naming any other repository fails before a request is made. It limits the blast radius of a leaked or misused token and fits the scope-of-use rule.
- **C5** The first stable release is M1 only. Shipped aliases and JSON shapes are frozen from then on, so M1 ends with a design freeze review.
- **C6 Dedupe is in-memory and best effort.** Create issue and add comment take an optional `dedupeKey`. A repeat of the same connection, repo and key inside a window (default 10 minutes) returns the existing issue number and URL, not an error. Nothing is persisted and no marker is written into issue or comment bodies, so a crash can still double-post (documented, as with Deploy Hooks' coalescing). This needs no storage and no search calls, so S3 shrinks to confirming the secondary limits.
- **C7 Dispatch outputs.** Run id and URL are optional outputs (null when GitHub returns none), so the frozen shape holds either way. If S2 shows no run id is returned, *Get workflow run* still takes a run id only; the dispatch-then-check use case is documented as available only when a run id is known, and no correlation workaround ships in M1.
- **C8 `AllowedRepositories`** matches `owner/name` exactly and case-insensitively. A renamed or transferred repo must be re-listed (the package never follows redirects). It applies to every action, including *Get workflow run* (repo plus run id).
- **C9 `ApiVersion`** is sent as `X-GitHub-Api-Version`. When unset, a version constant pinned at build time is used, never "latest", so frozen shapes cannot drift. Raising the pin is a deliberate minor.
- **C10 If S1 (credential isolation) fails,** stop and bring it to Pascal. It is a "Pascal decides" gate, as in Jira. Jira's and Deploy Hooks' isolation checks (S7) passed on the same helper, so S1 is expected to be a repeat, not a new risk.

## 7. Functional spec (M1)

Connection: `community.github.token` ("GitHub (fine-grained token)"): credential name, `AllowedRepositories`, optional `ApiVersion` pin. Fixed host `https://api.github.com`, no redirects followed.

| Alias | Action | Core inputs | Outputs |
|---|---|---|---|
| `community.github.dispatchWorkflow` | Dispatch workflow | repo, workflow file or id, ref, inputs as key/value rows (GitHub's input limits apply) | status, batch id (queued or joined only), run id and URL (set when the connection's window is 0) |
| `community.github.repositoryDispatch` | Send repository dispatch | repo, event type, client payload as key/value rows (at most 10 properties, size capped) | status, batch id (queued or joined only) |
| `community.github.createIssue` | Create issue | repo, title, body (text or markdown), labels, assignees | issue number, URL |
| `community.github.addIssueComment` | Add issue comment | repo, issue number (text, parsed by the package), body | comment id, URL, duplicate |
| `community.github.putFile` | Create or update file | repo, path, branch (repository and branch take no bindings), content, commit message, mode (create only or overwrite) | commit SHA, file URL |
| `community.github.getWorkflowRun` | Get workflow run | repo, run id (text, parsed by the package) | status, conclusion, completed, URL |

Rules that apply to every action:
- **Coalescing** for the two dispatch actions is opt-in on the connection (default 0: dispatch at once and return the run id). With a window, identical requests produce one dispatch, keyed by connection and target as in Deploy Hooks; only requests with exactly the same inputs merge, and a pending batch lost to a crash is accepted and documented.
- **Dedupe** for create issue and comment: optional `dedupeKey`, in-memory and best effort (C6). The key is reserved before the request, so runs that overlap wait for the first; a failed call is forgotten so a retry can post. The credential and allow-list are checked before any lookup.
- **Bounded**: request bodies and responses are size-capped; file content is capped (starting at 1 MB, builder confirms); no force pushes; `putFile` never defaults to overwrite; it writes only to the branch named in the input.
- **Errors** map to a small set of stable categories (auth, not found, validation, conflict, rate limited, upstream) with scrubbed messages and a null `InnerException`.
- **Commit action limits:** a path under `.github` is always refused. A credential can also set `AllowedBranches` and `AllowedPathPrefixes` (optional, comma-separated); when set, a write outside them fails before any request. Contents write is push access to the repository, so the README states that anyone who can author an automation can commit to the allowed repositories.
- **Commit action warning** in the README and the action's help: content goes into a repository, so use a private repo unless the content is public.

## 8. M2: webhook path (outline)

- Authenticator `community.github.signature`: HMAC-SHA256 over the raw body against `X-Hub-Signature-256`, constant-time compare, a replay guard keyed on a hash of the signed body per automation (the `X-GitHub-Delivery` header is not signed, so it keys nothing and is only checked for shape), a body size cap, secret in the credential store.
- Action *Read GitHub webhook event*: parses `release`, `workflow_run`, `issues` and `ping` into typed outputs, following Jira's design. HQ has no custom webhook triggers, so the generic webhook trigger plus authenticator carries it (per the Jira design [verified]).
- Needs spike S5 (live delivery through a tunnel) and a security review before release. Ships as `17.1.0` and `18.1.0` and later `19.1.0`.

## 9. Technical design

Mirrors Jira and Deploy Hooks: plain class library `src/Umbraco.Community.Automate.GitHub/`, `IGitHubClient` behind an interface, a response handler that maps errors, the credential helper copied from the frozen contract (canonical hash check), `AutomateMajor` switch with per-line lock files, `eng/lines.txt`, `build/test.sh`. Demo site under `demo/`, HTTPS only. Isolation suites I01 to I09 inherited from Jira and Teams. Contract tests against recorded fixtures plus a live gate against the sandbox repo. Docs in the repo limited to `design.md`, `plan.md` and `spikes.md`; reviews stay in this workspace.

## 10. Spikes (M0, before the build)

| # | Spike | Why |
|---|---|---|
| S0 | Gap check: NuGet, GitHub and the Marketplace for an existing GitHub connector; check GitHub's trademark guidance for the package title | Do not duplicate; naming |
| S1 | Isolation: a step cannot read the credential or send it elsewhere (Jira's S7, repeated for GitHub) | The security gate; if it fails, stop and ask Pascal (C10) |
| S2 | Does `workflow_dispatch` return a run id today? | Whether the run id output is populated (C7) |
| S3 | Confirm GitHub's secondary limits on issue, comment and commit creation, and `Retry-After` behaviour | Retry and coalescing settings (dedupe itself is C6) |
| S4 | Confirm the Automate 19 packages and ranges copied from Jira and Deploy Hooks, and a `net11.0` build | The 19 line (buildable now, per section 4) |
| S5 | (M2) Webhook delivery through a tunnel; signature and replay behaviour | M2 gate |

## 11. Testing

- Unit tests with recorded fixtures, run per line (`build/test.sh`).
- Isolation and architecture suites inherited from Jira.
- A live gate on a personal sandbox repository (private, with a trivial workflow that accepts `workflow_dispatch` and `repository_dispatch`) on Umbraco and Automate 17 and 18 before release, and on 19 before the 19 release. Every action live-checked, including the negative cases (wrong token, repo not on the allow-list, repo not found, rate limit handling by fixture).
- Release checks workflow run by hand on the release branch, never on PRs. Re-run after a new Umbraco minor.

## 12. Release and distribution

Aligned with the Umbraco lines:

| Step | What | When |
|---|---|---|
| 1 | M0 spikes, M1 build and live gate on 17 and 18; 19 built and checked on the RC | Start after the December hotfix round is under way, or earlier if allowance allows |
| 2 | **`17.0.0` and `18.0.0` stable** from one tag `release/0.0` (the newer repos' scheme: `release/<minor>.<patch>` packs 17 and 18 together) | After M1's design freeze review and green live gate |
| 3 | `19.0.0` stable from tag `release/19.0.0` (`release/19.*` packs line 19 only, so holding 19 does not affect the 17 and 18 tag or CI) | After Umbraco 19.0.0 is stable and the 19 live gate is re-run on it |
| 4 | M2 as `17.1.0`, `18.1.0`, `19.1.0` | After S5 and the security review |

- NuGet trusted publishing via the `nuget` environment, SHA-pinned actions, lock files with `--locked-mode`, tag ruleset, public repo before the first CI push, CodeQL on. The repo is created and made public by Pascal.
- Tags: `umbraco`, `umbraco-marketplace`, `umbracopackage`, `umbraco-automate`, `automate`, `github`. `umbraco-marketplace.json` at the repo root, listing goes live at the first stable release. Screenshots from the demo site with fictional data only.
- Memory and the workspace README get a row for this package (number 20) when the build starts.

## 13. Risks

- **Frozen from day one.** Stable means aliases and JSON shapes cannot change in a major. Mitigation: the design freeze review at the end of M1 and a smaller first surface.
- **Token custody.** A leaked token can act on the repositories it is scoped to. Mitigation: per-credential `AllowedRepositories`, short-lived fine-grained tokens, the isolation spike, scrubbed errors.
- **Content into Git.** `putFile` can publish private content to a public repo. Mitigation: no default overwrite, README warning, no auto-created repos.
- **Rate limits and secondary limits** on issue and comment creation. Mitigation: honour `Retry-After`, coalesce, dedupe.
- **Umbraco 19 not stable yet.** Mitigation: C1.
- **Maintenance.** One more package across three Umbraco lines. Accepted by Pascal.

## 14. Left to the builder

Exact Automate base types and attributes per line, exact GitHub request and response shapes and limits (verify in S0 to S3), the file size cap, the package and repo layout details, test naming, and the CI matrix (copy Jira's and Deploy Hooks').

## 15. Questions for Pascal

None open. C1 to C5 above are my calls for review.
