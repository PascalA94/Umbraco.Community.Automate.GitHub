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

## S5: webhook delivery through a tunnel (M2, not started)
