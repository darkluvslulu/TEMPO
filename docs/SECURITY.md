# Security

TEMPO stores a person's calendar on their own machine. The security posture is therefore mostly about supply
chain integrity, data preservation and honest failure reporting — not about defending a server we do not run.

## What is in scope today

- **Local data only.** The database is a SQLite file under `%LOCALAPPDATA%/Tempo/tempo.db`. There is no network
  client in the shipping app yet: `Tempo.Sync.Client` is a placeholder and no code path opens a socket.
- **No credentials are stored.** No tokens, passwords or API keys exist in the repository, the build or the
  database schema. Anything that later needs a secret must go through the Windows credential store, not
  `appsettings.json`; this document must be updated when that changes.
- **Single user.** There is no authentication or authorisation, because there is no remote party.

## Supply chain

| Control | State |
|---|---|
| Central package management | All versions pinned in `Directory.Packages.props`; no project contains a version |
| Transitive pinning | `CentralPackageTransitivePinningEnabled`, so a vulnerable transitive package can be overridden without a direct reference |
| Vulnerability audit | `tools/Tempo.DependencyAudit`, run in CI after the build. **Fail closed**: exit 0 clean, 1 vulnerable, 2 could not verify. See [DEPENDENCIES.md](DEPENDENCIES.md) |
| NuGet audit during restore | `NuGetAuditMode=all`, `NuGetAuditLevel=low` |
| Reproducible restore | `packages.lock.json` committed for every project; CI restores with `--locked-mode` so a version that changed without its lock file fails with NU1004 |
| Timezone data freshness | NodaTime 3.3.7 ships IANA TZDB 2026f; `TzdbFreshnessTests` fails if the shipped version regresses or if the data behind the version string is stale |
| GitHub Actions | Pinned to commit SHAs, `persist-credentials: false`, `permissions: contents: read` |

The audit tool is a program rather than a text match on purpose. The previous PowerShell gate failed only when
the human-readable output contained a specific sentence, so an unreachable feed, a timeout or a changed output
format produced a green build. A gate that cannot distinguish "nothing found" from "could not look" is worse
than no gate, because it produces confidence.

## Data integrity as a security property

Calendar data is the user's record of commitments. Losing or silently altering it is the most damaging thing
this application can do, so the following are treated as security requirements rather than features:

- **Reads never mutate.** A row that cannot be interpreted is excluded from results and reported with its table,
  id, reason and offending value. It is never deleted, rewritten or "repaired" in place.
- **No silent omission.** `QueryResult<T>.IsComplete` and `DatabaseScanReport.IsComplete` are explicit; startup
  scans every row and warns when the calendar is incomplete.
- **No silent overwrite.** `RenameEventAsync` distinguishes *unreadable* from *missing* rather than treating an
  unreadable record as absent and creating a second one.
- **Failures are visible.** A database that cannot be opened is logged with its reason and stated in the
  window's status banner, which stays until dismissed. A calendar that is empty because storage failed must not
  look like a calendar that is empty because nothing was scheduled.
- **Destructive operations are guarded, not automatic.** A pre-migration backup is verified before it is trusted;
  a restore refuses a target with newer migrations or later writes unless a caller explicitly overrides, keeps
  the file it replaced, and appends one audit line per restore. Nothing restores itself.

## Secrets and repository hygiene

- No secrets in source; the `.gitignore` covers `*.db`, `*.db-wal`, `*.db-shm`, build output and local artefacts.
- Backups live beside the database under `backups/`, carry a SHA-256 in a sidecar file so tampering or
  truncation is detectable, and obey the same "local only" rule: they are never uploaded.
- CI logs contain package names and versions only. The audit tool writes a JSON artefact with no environment
  details beyond the target path.
- Error messages quote values that came from the local database (a time zone id, a date). They never contain
  file contents, credentials or user paths beyond the database location itself.

## Known limitations

- **Secret scanning and push protection cannot be enabled from a workflow.** They are repository settings that
  require organisation or repository owner action; the README records the current state instead of claiming
  coverage the repository does not have.
- **No signed releases or reproducible binaries yet.** The build is deterministic and lock-file pinned, but no
  artefact signing exists.
- **Backups are not encrypted.** They sit in the user's local application data like the database itself, so they
  inherit its file permissions and add no protection of their own.
- **Dependabot alerts are advisory only.** Pull requests are opened, reviewed and merged by a human; no automatic
  merge is configured, and upgrades that would break the build (Avalonia 12) stay open deliberately.

## Reporting

Open an issue at <https://github.com/darkluvslulu/TEMPO/issues>. For anything that could expose a user's data,
report it privately through GitHub's security advisory flow rather than in a public issue.
