# Security Policy

## Reporting a vulnerability

Report vulnerabilities privately through this repository's **Security → Advisories → Report a vulnerability**
(private vulnerability reporting is enabled for this repository). Do not open a public issue, and do not
attach exploit details to a discussion.

Please include the version or commit you tested, what an attacker gains, and the smallest reproduction you
have. If the report is about the SQLite layer, say which engine version `sqlite_version()` reports.

You can expect an acknowledgement within 7 days. This is a pre-1.0 project maintained in spare time, so a fix
may take longer than that; the advisory will keep you updated while it is open.

## Supported versions

Only `main` is supported. There are no release tags yet, so there is no backport branch.

## What is in scope

- The desktop application: parsing of calendar data, file and log handling, the SQLite persistence layer,
  update and dependency integrity.
- The dependency graph: a vulnerable transitive package is a reportable issue here too.

## Out of scope

- Anything requiring code execution as the local user on a machine the user already controls.
- Sync and server features that do not exist yet. `Tempo.Server` currently exposes a health endpoint only;
  when sync lands, TLS-only transport, per-device tokens and server-side authorisation on every calendar
  operation become in scope and will be documented here before they ship.

## How the project protects itself

- Dependency auditing on restore for direct and transitive packages at every severity, plus a CI gate
  (`scripts/audit-deps.ps1`).
- Dependabot alerts and security updates are enabled, alongside secret scanning with push protection.
- CI builds with analyzers as errors and requires formatting to be clean.
- The main branch requires a pull request with passing checks; direct pushes are restricted.
