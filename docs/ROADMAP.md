# Roadmap

1. **M1 Foundation — done and verified.** Builds with zero warnings on .NET SDK 10.0.404, 332 tests pass,
   `dotnet format --verify-no-changes` is clean, the dependency audit is fail-closed, restores are locked and
   no package has a known vulnerability.
2. **M2 Calendar layouts — done.** Day, Week, Month, Year and Agenda render real layouts over in-memory data,
   with drag, resize, editing, duplicate/delete, search and theming. Navigation is anchor-based, so paging is
   reversible. Remaining M2 work is polish, tracked below rather than as a milestone.
3. **M3 State engine + indexed lookup + real benchmarks — storage wired.** Benchmarks exist
   (`benchmarks/Tempo.Benchmarks`, results in `docs/PERFORMANCE.md`); the desktop reads and writes SQLite through
   `ICalendarStore` and caches a window of years. A dedicated state engine is still not needed: the window cache
   plus indexed queries covers the same ground without a second model.
4. **M4 Recurrence (RFC 5545) and exceptions; DST edge cases.**
5. **M5 ICS import/export.**
6. **M6 Sync protocol, outbox, server (PostgreSQL), WebSocket + REST recovery, conflicts.**
7. **M7 Sharing, notifications, packaging/installer.**

## Known work not yet scheduled

- **Event model consolidation** — done through storage: `EventMapper` is the single row↔event boundary, reminder
  and colour are stored, deletion is soft, and the UI reads and writes reality. `UserEvent` remains as the
  editor's draft view model by decision, not by omission. [EVENT_MODEL.md](EVENT_MODEL.md) records this.
- **Persistence wiring** — done. See the status banner, the queued writer and the projection in
  [ARCHITECTURE.md](ARCHITECTURE.md).
- **Persistence gaps** recorded in [DATABASE.md](DATABASE.md): no repair path for rejected rows, no UI for
  choosing a backup to restore, undefined behaviour when two processes migrate at once, no shutdown checkpoint,
  and soft-deleted rows are never purged.
- **Dead scaffolding** — 8 of 13 source projects contain only an `AssemblyMarker`, and `CalendarService` is
  unused. Remove or implement them before M4.
- **Dependency currency** — Avalonia 11.3.6 (12.x available and deliberately not taken: it fails to compile
  with CS0122 `'Gestures' is inaccessible`), `SourceGear.sqlite3` 3.50.3 (3.55.0 available), test SDK 17.14.1
  (18.x available). NodaTime is current at 3.3.7. See [DEPENDENCIES.md](DEPENDENCIES.md).
- **Repair tooling** — rejected database rows are reported and left untouched. A guided repair that shows the
  row and writes a corrected value, with its own migration and user confirmation, is not built.
- **Richer startup diagnostics** — the banner now reports an unopenable database, unreadable records and failed
  writes. A screen that lists each rejected row, links it to a repair or restore action and shows migration
  history is still outstanding.
