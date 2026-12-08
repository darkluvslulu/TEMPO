# Database
SQLite via Microsoft.Data.Sqlite; file at `%LOCALAPPDATA%/Tempo/tempo.db`. `STRICT` tables.

## Migrations
Embedded `Migrations/NNNN_name.sql`, applied in ordinal order, each in a transaction, recorded in `schema_migrations`. Never edit an applied migration; add a new one.

## Schema v1
- `calendars(id, name, color_hex, time_zone_id)`
- `events(id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id, start_date, end_date, revision, created_ms, updated_ms)`
  - `timing_kind` 0 = timed (utc ms + tz), 1 = all-day (ISO dates, inclusive end).
  - Partial indexes for timed and all-day range queries.

## Known gaps

Recorded because they are real risks, not because they are imminent:

- No `busy_timeout` on the connection string, so a concurrent writer gets `SQLITE_BUSY` immediately rather
  than waiting. WAL makes this rare, not impossible.
- `timing_kind` is not tied to its columns by a `CHECK`: a row with `timing_kind = 0` and null `start_utc_ms`
  is accepted by the schema and only fails later, when mapping it.
- No delete API on `ICalendarRepository`, and no tombstone column. Deletes must become soft deletes when sync
  lands, so they will need a migration and a sync-visible row rather than a `DELETE`.
- Applied migrations are recorded by version but not by checksum, so an edited migration file is not detected.
- `DatePattern.Parse(...).Value` throws on a corrupt `start_date`/`end_date`; a single bad row can fail an
  entire range read. Prefer skipping and logging, or a validation pass on open.

## Planned
Outbox, incoming-operation log, sync cursor, recurrence rules/exceptions, tombstones (see ROADMAP and
[EVENT_MODEL.md](EVENT_MODEL.md)).
