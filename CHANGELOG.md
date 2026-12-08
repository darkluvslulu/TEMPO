# Changelog

Format: Keep a Changelog. Versioning: SemVer.

All entries below were verified in this environment with the .NET SDK 10.0.404 on Windows-targeted net10.0
projects: `dotnet build Tempo.slnx -c Release` succeeds with zero warnings, `dotnet test` passes 332 tests
across five projects, and `dotnet format --verify-no-changes` reports no differences.

## [Unreleased]

### Added

- **Events are stored, not just displayed.** The desktop screen now reads and writes a real SQLite database
  through `ICalendarStore`. `PersistentEventStore` caches the year either side of the visible date, merges a
  reloaded window, queues writes in order and reports a failed write instead of losing it silently. Creating,
  editing, duplicating, dragging and deleting all reach storage; the samples that the design was built on are
  behind `includeSamples: false` so a real calendar never shows fabricated rows. Details: `docs/ARCHITECTURE.md`.
- **The status banner tells the truth about storage.** A database that cannot be opened, a migration that fails
  or rows TEMPO cannot read are stated in words at the top of the window and kept until dismissed, rather than
  leaving a calendar that merely looks empty.
- **Reminders, per-event colours and soft deletion are stored.** Migration `0002` adds nullable
  `reminder_minutes`, `color_hex` and `deleted_ms`; nothing existing is rewritten and `NULL` keeps its old
  meaning. `EventMapper` is the single place a row becomes an event and an event becomes a row, and a partial
  `EventEdit` distinguishes "unchanged" from "cleared".
- **Migration history is verified, and the schema is backed up before it changes.** Each applied migration's
  checksum (CRLF/BOM-normalised SHA-256) is recorded and re-checked; a mismatch stops the run with
  `MigrationIntegrityException` instead of pretending the schema is current. Before a migration changes an
  existing database, `SqliteBackupService` takes an online backup, verifies it with `PRAGMA integrity_check`,
  writes a SHA-256 sidecar and keeps the newest ten.
- **A verified restore path exists.** `DatabaseRecovery` restores a checked backup over a damaged database,
  refusing a backup newer data has since superseded, preserving the replaced file, removing stale WAL/SHM
  sidecars and appending one JSON line per restore to `recovery-audit.jsonl`. It is a restore, never called a
  rollback, and it is never automatic.

### Fixed

- **One unreadable database row no longer hides the rest of the calendar.** Reads map every row independently
  and return `QueryResult<T>` — the records that mapped plus a `RecordRejection` per row that did not, naming
  the table, primary key, a machine-readable reason and the offending value. A missing time zone, a malformed
  date, a reversed all-day range, an unknown `timing_kind` and a malformed id are distinguished instead of
  surfacing as one `FormatException`. Rejected rows are never modified or deleted. `ScanEventsAsync` finds rows
  no range query would return (a `24/12/2026` date sorts outside every window), and startup logs one line per
  rejection plus a summary warning. Details: `docs/DATABASE.md`.
- **Multi-day all-day events no longer lose their final day.** The splitter and the documented mapping rule
  disagreed: one treated the end date as inclusive, the other subtracted a day at midnight. `AllDaySpan` is now
  the single authority — an inclusive `LocalDate` pair with a `DayCount` and a window-clipped `Days`
  enumeration — and only the explicit `IsAllDay` flag selects the rule, never a midnight timestamp. A timed
  midnight-to-midnight event is no longer mistaken for an all-day event. Details: `docs/EVENT_MODEL.md`.
- **Wall-clock times in a DST gap resolve deterministically.** `EventTiming.CreateTimed` uses NodaTime's
  `InZoneLeniently`: a time that does not exist moves forward by the gap length, an ambiguous time takes the
  earlier offset, and if both ends land in the same gap the end is recomputed from the intended wall-clock
  duration so a 30-minute event never becomes zero-length. Tested on `America/New_York`, `Australia/Sydney` and
  the thirty-minute `Australia/Lord_Howe`.
- **Startup no longer blocks the UI thread on the database.** Migration and the diagnostic scan run on the
  thread pool after the window is created; a failure is logged with its reason and reported as "running without
  persistence" instead of being swallowed by a `catch` that only wrote a log line.
- **The dependency audit fails closed.** The PowerShell gate failed only when the human-readable output
  contained a specific sentence, so an unreachable feed, a timeout or a changed format produced a green build.
  `tools/Tempo.DependencyAudit` reads the JSON and distinguishes Clean (exit 0), Vulnerable (exit 1) and
  CannotVerify (exit 2) — only 0 is green, and `--json` records `outcome` and `verified`.
- **A new project can no longer bypass the architecture rules.** The rule test discovers projects from
  `Tempo.slnx` instead of a hard-coded list; an undeclared project is a violation, and a rule for a project that
  no longer exists is a violation too.

- **Month and year navigation no longer drift.** Paging kept the clamped date instead of the date the user had
  chosen, so 31 March → next → previous landed on 30 March, and 29 February 2028 → next → previous landed on
  28 February 2028. Navigation now stores an anchor (year, month, day) and pages in absolute months and years;
  the anchor is only clamped when a concrete date is needed for rendering. Regression tests cover month ends,
  leap days, year boundaries and every pair of views.
- **Muted text failed WCAG AA.** `TertiaryTextBrush` and `SecondaryTextBrush` were raised to `#6A667E` and
  `#605D74` (5.09:1 and 5.86:1 on the surface, 4.62:1 and 5.31:1 on the today tint), and the checked
  segmented button now uses `ActionBrush` for its background so its label clears AA. Ratios are asserted by
  `ContrastTests`, which reads the actual brush definitions. See `docs/DESIGN_SYSTEM.md`.

### Changed

- **NodaTime 3.2.2 → 3.3.7, carrying IANA TZDB 2026f** (was 2025b). Stale zone data was invisible to the
  vulnerability audit and the test suite. `TzdbFreshnessTests` pins the minimum verified release and asserts the
  Cuba no-fall-back change that only exists in 2026f, so a package that claims the version but carries older
  data fails too. See `docs/DEPENDENCIES.md`.
- **Restores are lock-file pinned.** Every project commits `packages.lock.json` and CI restores with
  `--locked-mode`; a version that changes without its lock file fails with NU1004. Verified by reverting NodaTime
  to 3.3.6 and observing the rejection, then restoring it.
- **Reads return `QueryResult<T>`.** `ICalendarRepository`'s read methods now return items plus rejections rather
  than throwing on the first bad row; call sites assert completeness where they need it.
- **`CalendarService.RenameEventAsync` distinguishes *unreadable* from *missing*.** An unreadable record no
  longer looks like an absent one, which would have created a duplicate on rename.
- **Connections set `PRAGMA busy_timeout = 5000`**, so a reader waits for a writer instead of failing
  immediately with `SQLITE_BUSY`.
- **`Tempo.Desktop` declares its `Tempo.Domain` reference** instead of relying on a transitive compile
  reference; the architecture table records why (the desktop projects domain events into the per-day view
  model).
- **Unused `Serilog.Sinks.Console` version removed** from central package management.

- **Year view costs a fifth of what it did.** It built an `EventItem` — with layout, brushes and commands — for
  every event in the year just to know which days get a dot; it now projects dates into a `HashSet`. Page
  construction fell from 515 µs/1 MB to 88 µs/284 KB. Weekday headers and the hour gutter are also built once
  per page instead of in the constructor, taking the Day page from 4.8 µs to 2.1 µs. Before/after tables and
  the `CalendarPageBenchmarks` harness are in `docs/PERFORMANCE.md`.
- **Argument validation on public entry points.** Public methods and constructors now throw
  `ArgumentNullException` for null arguments instead of failing later with a `NullReferenceException`
  (CA1062), including the repository, drag sessions, event layout, search helpers and the drag controller.
- **Resize grips carry a typed marker.** They used a string in `Control.Tag`, which any style or binding can
  overwrite and which silently meant "bottom edge" when misspelt; they now use the `ResizeHandle.Edge`
  attached property.
- **Interface parameter names** no longer use reserved keywords (`to` → `toUtcExclusive`/`toInclusive`,
  `date` → `day`), and implementations match their interfaces (CA1716/CA1725).

### Added

- **`docs/SECURITY.md`** — supply-chain controls, data integrity as a security property, secrets hygiene and the
  limitations that remain (no repository-level secret scanning from a workflow, no signed releases).
- **`tests/Tempo.Persistence.Sqlite.Tests` corruption and reliability suites** (17 cases): unknown time zone,
  non-ISO date, reversed all-day range, equal timed range, unknown `timing_kind`, NULL paired columns,
  malformed id, unreadable row, many invalid rows in one table, empty database, large range, a scan that sees
  rows no range query returns, `busy_timeout`/WAL PRAGMAs, a read during a held write lock and a foreign-key
  violation.
- **`tests/Tempo.Domain.Tests` all-day and DST suites** (21 cases): `DayCount` for single-day, two-day,
  month-spanning, year-spanning, leap-day and whole-month events; window clipping; and the DST table on real
  IANA zones (gap, half-hour gap, overlap in both hemispheres, transition-crossing, midnight-to-midnight,
  invalid inputs). A further 4 cases in `TzdbFreshnessTests` pin the shipped timezone data.
- **`tests/Tempo.Desktop.Tests` splitter and startup suites** (15 cases): one-day, two-day, month-spanning and
  year-spanning all-day events keep their final day; a timed event ending at midnight belongs to the previous
  day; midnight-to-midnight is not all-day; a timed event across midnight splits into consecutive days; startup
  reports a corrupt row with table/id/reason while the valid row stays visible and the bad row is untouched
  across repeated starts.
- **`tests/Tempo.DependencyAudit.Tests`** (16 cases) and six reproducibility tests in `Tempo.Architecture.Tests`
  (13 cases in that project) — see the entries above.

- **Navigation round-trip tests** (59 cases) over month ends, leap days, year boundaries and view transitions,
  asserting that next-then-previous restores the original date and that navigation never mutates the selected
  date.
- **Contrast tests** (7 cases) that parse `Tempo.axaml`, composite alpha over the real surfaces and assert AA
  for body text and AAA for primary text.
- **`CalendarPageBenchmarks`** over all five views with `MemoryDiagnoser`, plus before/after results in
  `docs/PERFORMANCE.md`.
- **`.editorconfig` and `.gitattributes`.** Formatting is pinned so `dotnet format --verify-no-changes` gives
  the same answer on Windows and Linux, and analyzer severities are explicit per rule.
- **Analyzers as build errors.** `AnalysisMode=Recommended`, `TreatWarningsAsErrors=true`,
  `EnforceCodeStyleInBuild=true` in `Directory.Build.props`; the remaining warnings were fixed rather than
  suppressed, and the handful of rules turned off in `.editorconfig` each carry a comment explaining why.
- **CI gates.** Workflow actions are pinned to commit SHAs, `persist-credentials` is off, formatting and
  analyzer-clean builds are required, test results are uploaded once from a fixed directory, superseded runs
  are cancelled, and a weekly scheduled run catches new advisories.
- **`docs/EVENT_MODEL.md`**, the design for consolidating `CalendarEvent`, `UserEvent` and `SampleEvent` into
  one model with an explicit mapper, including field mapping rules, compatibility requirements and a six-stage
  migration plan. The migration has not started.

### Security

- **Dependency hardening (verified).** `Microsoft.Data.Sqlite` (bundled vulnerable `SQLitePCLRaw.lib.e_sqlite3`
  2.1.11) was replaced with `Microsoft.Data.Sqlite.Core` + `SQLitePCLRaw.config.e_sqlite3` 3.0.1 +
  `SourceGear.sqlite3` 3.50.3 (GHSA-2m69-gcr7-jv3q), and transitive `Tmds.DBus.Protocol` is pinned to 0.21.3
  (GHSA-xrw6-gwf8-vvr9). NuGet Audit covers transitive packages; CI gates on any advisory; a runtime test
  asserts the native SQLite version. `dotnet list package --vulnerable --include-transitive` reports none.
  Details: `docs/DEPENDENCIES.md`.
- **Repository settings.** Dependabot alerts and security updates are enabled, `main` requires a pull request
  with passing checks, and direct pushes are restricted. Secret scanning and push protection are repository
  settings that this repository's automation cannot enable — the API rejects the request for them — so they are
  recorded as a known gap in `docs/SECURITY.md` rather than claimed as coverage.
- P/Invoke to `user32.dll` is restricted to the system directory (CA5392).
- **New in this release:** a fail-closed dependency audit, lock-file pinned restores and current IANA timezone
  data. See `docs/SECURITY.md` and `docs/DEPENDENCIES.md`.

## [0.1.0] - Milestone 1

### Added

- Solution (`Tempo.slnx`), 13 source projects, 4 test projects, benchmark project, CI workflow.
- Domain: `TempoCalendar`, `CalendarEvent`, `EventTiming` (all-day date-only / timed zoned), typed ids.
- SQLite: connection factory (WAL), embedded-migration runner, repository, `0001_initial` schema.
- Avalonia shell with navigation and light/dark theme resources.
- Docs and Apache-2.0 licence.
