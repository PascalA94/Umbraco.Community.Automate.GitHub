# Changelog

Versions follow `<Umbraco major>.<minor>.<patch>`. One tag ships the 17 and 18 lines. A tag `release/19.*` ships the 19 line only. Stable releases only.

## Unreleased

## 18.0.0

First stable release. Ships 18.0.0 and 17.0.0 from one tag (`release/0.0`). The 19 line follows once Umbraco 19.0.0 is stable.

- Connection **GitHub (fine-grained token)** with package-owned credentials: the token and the allowed repositories live in configuration, and the connection holds only a name.
- Actions: **Dispatch GitHub workflow** (returns the run id and URL), **Send GitHub repository dispatch**, **Create GitHub issue**, **Add GitHub issue comment**, **Create or update GitHub file** and **Get GitHub workflow run**.
- Every action checks the repository against the credential's allow-list before sending anything.
- *Create or update GitHub file* never force-pushes, never writes under `.github`, is create-only unless Overwrite is on, and can be limited by `AllowedBranches` and `AllowedPathPrefixes`.
- Optional dedupe key on Create GitHub issue and Add GitHub issue comment. Optional coalescing of the two dispatch actions (off by default).
- Requests pin `X-GitHub-Api-Version: 2026-03-10`, go only to `https://api.github.com` and never follow a redirect.
- Checked live against a private sandbox repository on Umbraco 17.8.2 and 18.3.2: every action, the negative cases, and the token in no message, stored setting or database file.
