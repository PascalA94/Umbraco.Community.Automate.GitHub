# CLAUDE.md

`Umbraco.Community.Automate.GitHub`: Umbraco Automate actions for GitHub (dispatch workflows, create issues and comments, commit files), with package-owned credentials.
Plain class library in `src/Umbraco.Community.Automate.GitHub/` (no Razor, no client assets). One codebase builds Automate lines 17, 18 and 19.
Design `docs/design.md`, plan `docs/plan.md`, spikes `docs/spikes.md`.

**Never commit, push or publish.** Pascal commits, pushes, tags and releases.

## Lines and versions

- `AutomateMajor` (`17`, `18` or `19`, default `18`) picks the Automate and CMS ranges, the target framework (`net10.0` for 17 and 18, `net11.0` for 19), the package version (`<line>.<minor>.<patch>`), the `AUTOMATE_<line>` constant and its own `packages.<line>.lock.json`. `eng/lines.txt` lists the lines; `bash build/test.sh` runs the suites once per line. The 19 line needs the .NET 11 SDK first on PATH.
- Tags: `release/<minor>.<patch>` packs 17 and 18; `release/19.<minor>.<patch>` packs 19 only (`bash build/release-lines.sh <tag>`). Stable releases only: no alpha, beta or release candidate packages.
- Floors never below 17.8.2 and 18.3.2. Aliases, setting names and output names are permanent once released.

## Commands

```bash
bash build/test.sh        # restore, build and test every line (SQLite); or bash build/test.sh 17
bash build/check-vulnerable.sh
bash build/check-release-version.sh release/0.0
```

## Live gate

A demo-only driver runs every action through Automate against a sandbox repository (`demo/.../LiveGate`, compiled only with `-p:DemoLive=true`, Development and loopback only). Put the sandbox token under `Umbraco:Automate:GitHub:Credentials:sandbox:Token` in user-secrets (never in a file), start the demo for one line with `-p:DemoLive=true`, and run `python3 demo/Umbraco.Community.Automate.GitHub.DemoSite/LiveGate/live-gate.py <line>`; results go in `docs/spikes.md`. The demo's SQLite file cannot be downgraded: move `umbraco/Data` aside before running a different line.

## Keep

- All development and testing uses a personal GitHub account and throwaway sandbox repositories only. No other organisation's repository, token or data in tests, fixtures, demos or docs.
- The repo is public: no reviews, plans of record or local paths in it. `docs/` holds only `design.md`, `plan.md`, `spikes.md`. Fake test secrets carry `// gitleaks:allow`.
- Running the demo rewrites its tracked `appsettings.json`: `git checkout` that file before `git add`.
