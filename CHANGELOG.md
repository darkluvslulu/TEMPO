# Changelog

Format: Keep a Changelog. Versioning: SemVer.

All entries below were verified in this environment with the .NET SDK 10.0.404 on Windows-targeted net10.0
projects: `dotnet build Tempo.slnx -c Release` succeeds with zero warnings, `dotnet test` passes 193 tests
across four projects, and `dotnet format --verify-no-changes` reports no differences.

## [Unreleased]

### Fixed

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
- **Repository settings.** Private vulnerability reporting, secret scanning with push protection, Dependabot
  alerts and Dependabot security updates are enabled; `main` requires a pull request with passing checks and
  restricted direct pushes. See `SECURITY.md`.
- P/Invoke to `user32.dll` is restricted to the system directory (CA5392).

## [0.1.0] - Milestone 1

### Added

- Solution (`Tempo.slnx`), 13 source projects, 4 test projects, benchmark project, CI workflow.
- Domain: `TempoCalendar`, `CalendarEvent`, `EventTiming` (all-day date-only / timed zoned), typed ids.
- SQLite: connection factory (WAL), embedded-migration runner, repository, `0001_initial` schema.
- Avalonia shell with navigation and light/dark theme resources.
- Docs and Apache-2.0 licence.
