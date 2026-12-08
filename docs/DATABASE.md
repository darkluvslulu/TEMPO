# Database

SQLite via Microsoft.Data.Sqlite; file at `%LOCALAPPDATA%/Tempo/tempo.db`. `STRICT` tables.

## Migrations

Embedded `Migrations/NNNN_name.sql`, applied in ordinal order, each in a transaction, recorded in
`schema_migrations`. Never edit an applied migration; add a new one.

Migration runs at startup, after the window exists and never on the UI thread (`DatabaseStartup.InitialiseAsync`,
see [ARCHITECTURE.md](ARCHITECTURE.md)). A database that cannot be opened or migrated does not stop the app: it
is logged with its reason and the window says it is running without persistence.

### Verified history

`schema_migrations` stores `version`, `applied_utc` and `checksum`. The checksum is SHA-256 over the migration
text normalised for line endings (CRLF and CR become LF) and a leading BOM, recorded lower-case hex. Every run
recomputes it for each already-applied version and stops with `MigrationIntegrityException` on a mismatch. That
is deliberate: a changed migration file means the schema on disk may not be the schema the code expects, and
continuing would build on a false assumption. Rows written before checksums existed are adopted once with a
baseline recorded in `migration_notes`; that is adoption, not a rewrite of a mismatched checksum.

`migration_notes(version, note, recorded_utc)` records anything about a migration that is not evident from the
schema, so an operator can see why a run did something unusual.

### Backups before a schema change

When the ledger already has rows — a fresh database has nothing to protect — `SqliteBackupService` takes an
online backup through SQLite's backup API before any migration writes. A file copy is not used: with WAL, a
copy of the `.db` alone can be missing committed pages. The backup is verified with `PRAGMA integrity_check`,
hashed with SHA-256 and given a sidecar `.json` (`"Format": "tempo-backup/1"`) recording the source and target
versions. Files are named `tempo-{yyyyMMddTHHmmssfffZ}-from-{source}-to-{target}.db` under `<db dir>/backups`,
retention 10, and the newest is never pruned. If the backup fails, the migration does not start.

### Restoring one

`DatabaseRecovery` restores a verified backup over a damaged database. It refuses when the target has newer
migrations or later writes than the backup (`MAX(updated_ms)`), unless the caller explicitly passes
`allowNewerTarget`; it preserves the replaced file rather than deleting it; it removes stale `-wal`/`-shm`
sidecars, because a stale WAL replayed over a restored file would corrupt it; and it appends one JSON line per
restore to `recovery-audit.jsonl` in the backup directory. This is a restore, not a migration rollback, and it
never runs automatically.

## Schema

- `calendars(id, name, color_hex, time_zone_id)`
- `events(id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id, start_date, end_date, revision, created_ms, updated_ms, deleted_ms, reminder_minutes, color_hex)`
  - `timing_kind` 0 = timed (utc ms + tz), 1 = all-day (ISO dates, inclusive end).
  - Partial indexes for timed and all-day range queries, plus `ix_events_alive` for rows not deleted.
  - `deleted_ms` is a soft delete: the row stays, queries exclude it, and a deletion is therefore reversible.
  - `reminder_minutes` is an offset in minutes; `NULL` means no reminder, `0` means at the time of the event.
  - `color_hex` is `#RRGGBB` for this event only; `NULL` means it follows its calendar.
  - `schema_migrations` and `migration_notes` record what ran and why.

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
pairing of `timing_kind` with its columns is *not* enforced by a `CHECK` or a trigger. SQLite cannot add a
`CHECK` to an existing table without rebuilding it, and a trigger would also reject rows written by another
tool or an older build — including the deliberately malformed rows the fault-isolation tests need in order to
prove that one bad record cannot hide the rest of a calendar. Ambiguity is therefore detected where it matters:
`EventMapper` reads `timing_kind` first, ignores the other column set, and reports the row with `MissingField`
rather than guessing. `Migrations/0002` records this decision next to the schema.

## Known gaps

Recorded because they are real risks, not because they are imminent:

- **No repair path.** A rejected row is reported and left untouched. There is no UI that shows the row and
  writes a corrected value, and that needs its own migration and an explicit user action.
- **Concurrent startup is undefined.** Two processes starting at once are not serialised by a lock; the second
  waits on `busy_timeout`, but two migrations racing on the same file is not a defined scenario. Migrations are
  idempotent per version, which narrows but does not remove the risk.
- **Restore is not exposed in the UI.** `DatabaseRecovery` is tested and callable, but the window only reports
  the problem; choosing a backup is a deliberate, confirmed action that has not been built.
- **WAL is not checkpointed on shutdown.** The data is durable, and backups use the online API so they are
  complete, but no explicit `wal_checkpoint(TRUNCATE)` runs at exit.
- **Deleted rows accumulate.** Soft deletes are reversible by design; nothing purges them yet.

## Planned

Outbox, incoming-operation log, sync cursor, recurrence rules/exceptions, tombstones (see ROADMAP and
[EVENT_MODEL.md](EVENT_MODEL.md)).
