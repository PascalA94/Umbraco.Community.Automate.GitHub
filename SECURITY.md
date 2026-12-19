# Security Policy

## Supported versions

| Package version | Umbraco | Supported |
|---|---|---|
| 18.x | 18 (18.3.2 or later) | Yes |
| 17.x | 17 (17.8.2 or later) | Yes |
| 19.x | 19 (19.0.0 or later) | Yes |

Security fixes are released as patch versions on each supported line.

## Reporting a vulnerability

Please **do not** open a public issue for a security problem.

Report it privately through GitHub's private vulnerability reporting: go to the repository's **Security** tab
(https://github.com/PascalA94/Umbraco.Community.Automate.GitHub/security) and choose **Report a vulnerability**.

Please include the affected package version and Umbraco CMS version, steps to reproduce or a proof of concept, and the
impact as you understand it. You should get an acknowledgement within 5 working days. Once a fix is released, the
advisory is published with credit to you, unless you would rather not be named.

## What the package protects, and what it does not

The package acts on GitHub on your behalf. The fine-grained token it uses is a credential, and so is the list of
repositories it may touch.

What it does:
- Keeps the token, the allowed repositories, and the optional allowed branches and path prefixes in configuration under
  `Umbraco:Automate:GitHub:Credentials`, outside the database. A connection stores only a name.
- Reads the token in one place only (the GitHub client), to send a request, and never writes it to a step setting,
  output, run record, the package's own log lines, error message or export. Leak tests cover each failure path through
  the package's code. They do not cover the HTTP client's own logging and tracing (see below).
- Checks the repository against the credential's allow-list before any request, for every action, with an exact match on
  owner and name that ignores case and never follows a rename.
- Sends only to `https://api.github.com`, never follows a redirect, and reads at most 4 MB of an answer. Error messages
  are fixed text and never repeat GitHub's answer.
- Never force-pushes, writes only to the branch named in the step, refuses any path under `.github`, `.git` segments,
  `..` and odd characters, is create-only unless the step turns Overwrite on, and can be limited to named branches and
  folders per credential.
- Takes result links only from github.com and only inside the repository the request named.
- From 17.1.0, 18.1.0 and 19.1.0, checks GitHub's webhook signature (HMAC-SHA256 over the raw body, constant-time compare), refuses a replayed request (the same signed body) and any body over 25 MiB, and leaves both signature headers out of the stored run. Text read from an event is cleaned and shortened, and nothing from an event is used to build a request.

What it does not do:
- **It cannot stop an operator widening Automate's `AllowedConfigurationKeyPrefixes` over `Umbraco:Automate`.** That
  would let any automation author read the token through the HTTP Request action. The package detects it (a Critical
  log at start-up, and the store refuses to read) but cannot prevent the exposure. If it happens, revoke the token and
  purge the automation run records. Changes to the list need a restart.
- **Contents write is push access.** Anyone who can build or edit an automation in the workspace can commit, through
  *Create or update GitHub file*, to every repository, branch and folder the credential allows, and a repository's CI
  often runs what is committed. Limit the token to the repositories you list, use `AllowedBranches` and
  `AllowedPathPrefixes`, and keep branch protection on anything that deploys.
- Credential names are site-wide: anyone who can create an Automate connection can use any configured credential,
  within its allow-list.
- The outbound protection (no redirects, blocking private addresses) is Automate's, through its no-redirect client. A
  test pins that the package asks for that client, but the protection itself has not been exercised here.
- Coalescing and dedupe are in memory: a crash loses a pending batch, a restart forgets dedupe keys, and each server
  of a load-balanced back office has its own.
- **Request URLs can reach host logs and telemetry.** They hold the repository, workflow and file path, never the
  token (that is in a header). Exported dependency telemetry (OpenTelemetry, Azure Monitor, Application Insights)
  records them. Filter or restrict it if a repository or file path is sensitive.
- A dispatch is not idempotent. Only temporary failures are retried (5 s and 30 s), but a dropped connection can look
  the same as one before the request arrived, so a workflow can rarely run twice.
- Whether Umbraco Cloud resolves a separate credential per environment has not been verified.
- **Text from an event is other people's text.** `Sender`, `ReleaseTag`, `ReleaseName`, `WorkflowName`, `HeadBranch`, `IssueTitle` and `Labels` can be set by anyone who can open an issue or push a branch on a public repository. Cleaning removes control, bidi and tag characters; it does not make text safe to run, so do not bind it into a `run:` step, file content or an AI prompt without treating it as data.
- **A webhook has no timestamp.** GitHub signs none, so replay protection is a one-hour memory of the signed body, per automation, in each server's memory. A request whose body GitHub signed is accepted once an hour; replaying it, even with a changed `X-GitHub-Delivery` header (which the signature does not cover), is refused. After an hour or a restart it is accepted again. Two deliveries with byte-identical bodies inside an hour count as one, for example the same event sent by two webhooks to one address. The stored run of a webhook holds the delivery's body and its other headers, which can include names, emails and issue text.

## Rotating a leaked token

A leaked token lets anyone act on the repositories it covers, within its permissions.

1. Revoke it on GitHub: Settings, Developer settings, Personal access tokens, Fine-grained tokens, then delete or
   regenerate it. Do this first.
2. Create a new fine-grained token with only the repositories and permissions you need, and a short expiry.
3. Set the new value in configuration. The token is read on each call, so no restart is needed (changes to Automate's
   allow-list of configuration prefixes do need one).
4. Check the repositories' commits, issues and workflow runs for activity you did not expect.
5. If the old value could have reached a run record or a log, purge those as well.

## Scope

In scope: this package's code. Out of scope: vulnerabilities in Umbraco CMS or Umbraco Automate themselves; report
those to Umbraco through its security process.
