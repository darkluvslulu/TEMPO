# Roadmap

1. **M1 Foundation — done and verified.** Builds with zero warnings on .NET SDK 10.0.404, 277 tests pass,
   `dotnet format --verify-no-changes` is clean, the dependency audit is fail-closed, restores are locked and
   no package has a known vulnerability.
2. **M2 Calendar layouts — done.** Day, Week, Month, Year and Agenda render real layouts over in-memory data,
   with drag, resize, editing, duplicate/delete, search and theming. Navigation is anchor-based, so paging is
   reversible. Remaining M2 work is polish, tracked below rather than as a milestone.
3. **M3 In-memory state engine + indexed lookup + real benchmarks.** Benchmarks exist
   (`benchmarks/Tempo.Benchmarks`, results in `docs/PERFORMANCE.md`); the state engine itself is still the
   simple in-memory store.
4. **M4 Recurrence (RFC 5545) and exceptions; DST edge cases.**
5. **M5 ICS import/export.**
6. **M6 Sync protocol, outbox, server (PostgreSQL), WebSocket + REST recovery, conflicts.**
7. **M7 Sharing, notifications, packaging/installer.**

## Known work not yet scheduled

- **Event model consolidation** — the timing rules are implemented and shared (`AllDaySpan`,
  `EventTiming.CreateTimed`), but `UserEvent`, `CalendarEvent` and `SampleEvent` are still three shapes with no
  mapper between them. [EVENT_MODEL.md](EVENT_MODEL.md) records the contract and the staged migration; the
  remaining stages block wiring the UI to SQLite (M6 depends on it).
- **Persistence wiring** — the desktop still runs on in-memory data. The repository, migrations and schema
  exist and are tested, but nothing writes to them at runtime.
- **Persistence gaps** recorded in [DATABASE.md](DATABASE.md): no delete API, no `CHECK` tying `timing_kind` to
  its columns, no migration checksums, no pre-migration backup, no defined behaviour when two processes migrate
  at once. `busy_timeout` and per-row fault isolation are implemented.
- **Dead scaffolding** — 8 of 13 source projects contain only an `AssemblyMarker`, and `CalendarService` is
  unused. Remove or implement them before M4.
- **Dependency currency** — Avalonia 11.3.6 (12.x available and deliberately not taken: it fails to compile
  with CS0122 `'Gestures' is inaccessible`), `SourceGear.sqlite3` 3.50.3 (3.55.0 available), test SDK 17.14.1
  (18.x available). NodaTime is current at 3.3.7. See [DEPENDENCIES.md](DEPENDENCIES.md).
- **Repair tooling** — rejected database rows are reported and left untouched. A guided repair that shows the
  row and writes a corrected value, with its own migration and user confirmation, is not built.
- **UI for startup diagnostics** — a failed migration or rejected records are logged and summarised, but the
  window does not yet display them; the store is in-memory until the event-model migration finishes. Add the
  banner when persistence is wired, not before.
