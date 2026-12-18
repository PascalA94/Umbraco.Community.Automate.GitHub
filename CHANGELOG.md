# Changelog

Versions follow `<Umbraco major>.<minor>.<patch>`. One tag ships the 17 and 18 lines. A tag `release/19.*` ships the 19 line only. Stable releases only.

## Unreleased

## 19.1.0

First release of line 19, built and tested against Umbraco 19.0.0 and Umbraco Automate 19.0.0, on .NET 11. It ships from the tag `release/19.1.0` and has the same actions, authenticators and settings as 18.1.0 and 17.1.0, including receiving GitHub events. Nothing already released changes.

- Floors are Umbraco CMS 19.0.0 and Automate 19.0.0 (`[19.0.0, 20.0.0)` for both).
- The frozen surface (aliases, settings and output names) is unchanged and checked by the same snapshot test.
- Not checked against GitHub on line 19: the live gate ran on lines 17 and 18 only, because it needs a personal token.

## 18.1.0

Ships 18.1.0 and 17.1.0 from one tag (`release/1.0`). Adds receiving GitHub events. Nothing already released changes.

- Authenticator **GitHub webhook secret** (`community.github.signature`) for Automate's Webhook trigger: checks GitHub's `X-Hub-Signature-256` HMAC against a `WebhookSecret` kept in configuration, refuses a replayed request (the same signed body), and drops both signature headers from the stored run.
- Action **Read GitHub webhook event** (`community.github.readWebhookEvent`): turns `release`, `workflow_run`, `issues` and `ping` deliveries into typed outputs. Anything else gives an empty result with a warning, never an error.
- Checked live on the line 17 and line 18 demo sites through a tunnel to the sandbox repository: `ping`, issue, release and workflow run deliveries.

## 18.0.0

First stable release. Ships 18.0.0 and 17.0.0 from one tag (`release/0.0`). The 19 line follows once Umbraco 19.0.0 is stable.

- Connection **GitHub (fine-grained token)** with package-owned credentials: the token and the allowed repositories live in configuration, and the connection holds only a name.
- Actions: **Dispatch GitHub workflow** (returns the run id and URL), **Send GitHub repository dispatch**, **Create GitHub issue**, **Add GitHub issue comment**, **Create or update GitHub file** and **Get GitHub workflow run**.
- Every action checks the repository against the credential's allow-list before sending anything.
- *Create or update GitHub file* never force-pushes, never writes under `.github`, is create-only unless Overwrite is on, and can be limited by `AllowedBranches` and `AllowedPathPrefixes`.
- Optional dedupe key on Create GitHub issue and Add GitHub issue comment. Optional coalescing of the two dispatch actions (off by default).
- Requests pin `X-GitHub-Api-Version: 2026-03-10`, go only to `https://api.github.com` and never follow a redirect.
- Checked live against a private sandbox repository on Umbraco 17.8.2 and 18.3.2: every action, the negative cases, and the token in no message, stored setting or database file.
