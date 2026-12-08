# Database

SQLite via Microsoft.Data.Sqlite; file at `%LOCALAPPDATA%/Tempo/tempo.db`. `STRICT` tables.

## Migrations

Embedded `Migrations/NNNN_name.sql`, applied in ordinal order, each in a transaction, recorded in
`schema_migrations`. Never edit an applied migration; add a new one.

Migration runs at startup, after the window exists and never on the UI thread (`DatabaseStartup.InitialiseAsync`,
see [ARCHITECTURE.md](ARCHITECTURE.md)). A database that cannot be opened or migrated does not stop the app: it
is logged with its reason and TEMPO says it is running without persistence.

## Schema v1

- `calendars(id, name, color_hex, time_zone_id)`
- `events(id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id, start_date, end_date, revision, created_ms, updated_ms)`
  - `timing_kind` 0 = timed (utc ms + tz), 1 = all-day (ISO dates, inclusive end).
  - Partial indexes for timed and all-day range queries.

## Reading a row that cannot be interpreted

Reads return `QueryResult<T>`: the records that mapped, plus the records that did not. Nothing is repaired,
rewritten or deleted — a row TEMPO does not understand is still the user's data, and guessing at it is how
calendars lose events.

Each rejection carries the table, the primary key as stored, a machine-readable `RecordRejectionReason` and a
human-readable detail naming the offending value:

| Reason | Cause |
|---|---|
| `UnknownTimeZone` | `tz_id` is not in the bundled IANA database (the message quotes the shipped TZDB version) |
| `InvalidDate` | `start_date`/`end_date` is not ISO `yyyy-MM-dd`, or is not a real date |
| `InvalidAllDayRange` | an all-day event ends before it starts |
| `InvalidTimedRange` | a timed event ends at or before its start |
| `UnknownTimingKind` | `timing_kind` is neither 0 nor 1 |
| `MissingField` | a column required for this row's `timing_kind` is NULL |
| `MalformedIdentifier` | `id` or `calendar_id` is not a GUID |
| `UnreadableRecord` | the row could not be read at all; the detail carries the exception message |

`QueryResult<T>.IsComplete` is false when anything was rejected, so a caller cannot present a partial result as
the whole truth without ignoring an explicit flag.

### The range-query blind spot

A corrupt date is not always rejected — sometimes it is never seen. The timed and all-day range queries compare
stored dates lexically, so a value like `24/12/2026` sorts outside every plausible window and is silently
excluded, while `2026-1-1` sorts inside and is rejected with `InvalidDate`. A rejected row is visible; an
excluded row is not.

`ICalendarRepository.ScanEventsAsync` exists for that reason: it reads every row with no range predicate and
reports `(TotalRows, ValidRows, Rejected)`. Startup calls it and logs one line per rejection plus a summary
warning, so a database that contains unreadable rows announces itself instead of quietly showing a shorter
calendar.

### Quarantine

There is no quarantine table and no automatic move of bad rows: moving a row would be a destructive change made
on the user's behalf, and a failed interpretation is not proof the row is junk (a missing timezone in one build
may be present in the next after a tzdb update). The non-destructive equivalent is implemented — the row stays
where it is, is excluded from results it cannot join, and is named in a diagnostic that identifies it exactly.
A repair tool that writes a new value would need its own migration and an explicit user action; it is listed in
[ROADMAP.md](ROADMAP.md) rather than half-built here.

## Concurrency

The connection string sets `PRAGMA busy_timeout = 5000` and WAL, so a reader waits for a writer instead of
failing immediately with `SQLITE_BUSY`, and a reader is not blocked by an in-progress write. Pooling is disabled
so file handles are released deterministically on shutdown and in tests.

## Integrity constraints

`timing_kind` is constrained to `0`/`1`, and `calendar_id` has a foreign key with `ON DELETE CASCADE`. The
pairing of `timing_kind` with its columns is *not* enforced by a `CHECK`: a row with `timing_kind = 0` and a
NULL `start_utc_ms` is accepted by SQLite and rejected at mapping time with `MissingField`. Adding that `CHECK`
requires a table rebuild and is deferred until the event-model migration (stage 1) reviews data preservation and
rollback, as [EVENT_MODEL.md](EVENT_MODEL.md) requires.

## Known gaps

Recorded because they are real risks, not because they are imminent:

- Applied migrations are recorded by version but not by checksum, so an edited migration file is not detected.
- No pre-migration backup and no rollback path for a partially applied migration. A migration runs in a
  transaction, so a failure leaves the previous version, but there is no snapshot of the file to restore.
- No delete API on `ICalendarRepository`, and no tombstone column. Deletes must become soft deletes when sync
  lands, so they will need a migration and a sync-visible row rather than a `DELETE`.
- Startup migration is not guarded against two processes starting at once; `busy_timeout` makes the second wait,
  but two migrations racing on the same file is not a defined scenario.

## Planned

Outbox, incoming-operation log, sync cursor, recurrence rules/exceptions, tombstones (see ROADMAP and
[EVENT_MODEL.md](EVENT_MODEL.md)).
