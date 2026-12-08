# Roadmap

1. **M1 Foundation — done and verified.** Builds with zero warnings on .NET SDK 10.0.404, 193 tests pass,
   `dotnet format --verify-no-changes` is clean, and no package has a known vulnerability.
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

- **Event model consolidation** — the design is written and reviewed in [EVENT_MODEL.md](EVENT_MODEL.md);
  no code has been migrated. This blocks wiring the UI to SQLite (M6 depends on it).
- **Persistence wiring** — the desktop still runs on in-memory data. The repository, migrations and schema
  exist and are tested, but nothing writes to them at runtime.
- **Persistence gaps** recorded in [DATABASE.md](DATABASE.md): no `busy_timeout`, no delete API, no check
  tying `timing_kind` to its columns, no migration checksums.
- **Dead scaffolding** — 8 of 13 source projects contain only an `AssemblyMarker`, and `CalendarService` is
  unused. Remove or implement them before M4.
- **Dependency currency** — Avalonia 11.3.6 (12.x available), NodaTime 3.2.2 (3.3.x available),
  `SourceGear.sqlite3` 3.50.3 (3.55.0 available). See [DEPENDENCIES.md](DEPENDENCIES.md).
