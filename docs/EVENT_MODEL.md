# Event model consolidation

Status: **implemented.** Storage holds the full model; the desktop reads and writes it.

The timing rules below are enforced by tests and are the single authority for every layer that touches a date:
`Tempo.Domain/AllDaySpan.cs`, `Tempo.Domain/EventTiming.cs`, `Tempo.Persistence.Sqlite/EventMapper.cs` and the
desktop projection in `Tempo.Desktop/State/EventProjection.cs`. What each stage of the migration produced, and
the one thing that was deliberately kept, is recorded in "Migration status".

## Why this document exists

TEMPO carries three representations of an event, written at different times for different purposes, and they
did not agree with each other. They now agree because the rules live in one place and the boundary between them
is explicit: the editor drafts `UserEvent`, storage holds `CalendarEvent`, and rendering reads per-day rows
projected from it. This document records the compatibility rules, what is implemented, and which conversions
are lossy on purpose.

## Findings: what exists today

### 1. `CalendarEvent` — `Tempo.Domain/Models.cs`

The durable, time-zone-correct model. NodaTime throughout.

| Field | Type | Notes |
|---|---|---|
| `Id` | `EventId` | GUID value type, generated client-side |
| `CalendarId` | `CalendarId` | required |
| `Title` | `string` | required, trimmed |
| `Notes` | `string?` | |
| `Location` | `string?` | |
| `Timing` | `EventTiming` | closed union: `AllDay(LocalDate, LocalDate)` or `Timed(ZonedDateTime, ZonedDateTime)` |
| `Revision` | `long` | local edit counter, not the sync revision |
| `CreatedAt`, `UpdatedAt` | `Instant` | |

Mutation surface: `Create(...)`, `Edit(EventEdit, now)` as a partial edit, and `Delete(now)` as a soft delete.
`EventEdit` carries `Change<T>` values so "leave unchanged" and "clear" are distinguishable, and a reminder,
colour override, `DeletedAt` and `Revision` are part of the record. Storage exposes the same operations through
`ICalendarStore`; `ICalendarRepository` remains the lower-level interface with the same reach.

### 2. `UserEvent` — `Tempo.Desktop/State/InMemoryEventStore.cs`

What the editor actually produces and the store holds. `DateTime`, wall-clock, no zone, no revision.

| Field | Type | Notes |
|---|---|---|
| `Title`, `Start`, `End` | `string`, `DateTime`, `DateTime` | |
| `IsAllDay` | `bool` | a flag, not a union, so an all-day event still carries a time of day |
| `Calendar` | `CalendarOption` | UI-shaped: label + palette index, not a `CalendarId` |
| `Location`, `Description` | `string` | never null, so "no location" and "empty location" are indistinguishable |
| `Reminder` | `ReminderOption` | UI-shaped: label + offset; stored as `EventReminder` |
| `Id` | `Guid` | |
| `ColorIndex` | `int?` | per-event palette override; stored as `ColorHex` |

### 3. `SampleEvent` — `Tempo.Desktop/Sample/SampleEventSource.cs`

The per-day row the layouts draw, and the shape of deterministic design data. `DateOnly`, `TimeOnly`, plus
`Palette`, optional `OwnerId`, `Location`, `Description`. Stored events reach it through `EventProjection`.

### 4. `EventItem` — `Tempo.Desktop/ViewModels/EventItem.cs`

A view model, not a model, but it is also the currency of every UI action: `IEventScheduler.Resolve(EventItem)`
maps back to a `UserEvent` by matching owner id and sample key. Brushes, pixel offsets and commands live on it.

### Where the seams hurt

| Gap | Consequence | State |
|---|---|---|
| `UserEvent` has no zone, `CalendarEvent` requires one | Persisted events must be given a zone at save time; today nothing does, because nothing saves to SQLite | Open; `EventMapper` is the fix |
| `UserEvent.IsAllDay` is a bool with times attached | The end date used to be interpreted differently by the splitter and by the documented mapping rule, which shortened multi-day all-day events | **Closed**: `AllDaySpan` is the single authority and the flag, never a midnight timestamp, selects the rule |
| `Description` vs `Notes` | Two names, two nullabilities, no mapping | Open; documented below, renamed in stage 3 |
| Reminders, colour override, calendar identity | Exist only in the UI model; `CalendarEvent` cannot express them | Open; stage 1 |
| `CalendarEvent.Edit` cannot change notes/location/calendar | Editing a persisted event is impossible without `with` expressions outside the model | Open; stage 1 |
| No delete in the repository | `MainViewModel.RequestDelete` can only remove from the in-memory store | Open; stage 1 (soft delete) |
| `SampleEvent` is the only `EventItem` input | Anything that becomes a real event must be dressed up as a sample first | Open; stage 4 |
| `CalendarService` unused | The natural home for the mapping has no callers, so every call site improvises | Partially closed: `CalendarService` now has defined failure semantics (`RenameEventAsync` distinguishes *unreadable* from *missing*) and is covered by tests |

## Root cause

The domain model was designed for sync (zones, revisions, immutability) while the desktop model was designed
for a drag-and-drop prototype (wall-clock `DateTime`, UI-shaped options). Neither is wrong on its own; the
fault is that there is no boundary object between them, so every call site improvises. `CalendarService`,
which would be the natural home for that mapping, is unused.

## The timing model (implemented)

These rules are the contract. Every layer that needs to know which days an event occupies calls
`AllDaySpan`; no layer re-derives the rule from timestamps.

### All-day is calendar-day, inclusive at both ends

`EventTiming.AllDay(startInclusive, endInclusive)` is a pair of `LocalDate`, both of which are days the event
occupies. There is no time component and no zone, because an all-day event is not an instant.

- `DayCount` = `Period.Between(start, end, PeriodUnits.Days).Days + 1`, so a single-day event has a count of 1
  and a 30 January – 2 February event has a count of 4.
- `AllDaySpan.Days(start, end, windowFrom?, windowTo?)` enumerates each occupied day exactly once, clipped to
  the visible window. Clipping removes days *outside* the window and never the event's final day.
- A reversed range is rejected (`ArgumentException`) at construction rather than normalised; silently
  reordering a user's dates would hide a caller bug.

Consequences that are now tested: a two-day event occupies two days; a month-spanning event keeps 1 and 2
February; a year-spanning event keeps 1 and 2 January; a leap-day-spanning event counts three days.

### All-day is decided by explicit state, never by a midnight timestamp

`UserEvent` still carries a `DateTime End`, and the editor writes midnight for an all-day end date. Midnight is
therefore ambiguous: it can mean "the inclusive last all-day date" or "the instant the timed event ends". The
`IsAllDay` flag resolves it, and only the flag does:

| `IsAllDay` | `End` | Days occupied |
|---|---|---|
| `true` | any `DateTime` whose date is `D` | `D` is the **last** occupied day (inclusive) |
| `false` | date `D`, time `00:00`, later than `Start` | the event ends at the instant `D` begins, so the last *visible* day is `D - 1`, shown to 23:59 |
| `false` | any other value | `D` is the last occupied day, shown to the event's end time |

The persistence layer is stricter: `timing_kind` is an explicit discriminator column (`0` timed, `1` all-day)
and a row with `timing_kind = 1` is read as an inclusive date span from `start_date` to `end_date`, regardless
of what its timestamp columns contain. The repository's range query uses the same inclusive comparison
(`start_date <= to AND end_date >= from`), so storage retrieval and rendering agree with `AllDaySpan`. A timed
row whose end timestamp happens to be midnight is still a timed row. Rows whose discriminator is unrecognised
are rejected with a diagnostic (see `docs/DATABASE.md`) instead of being guessed at.

### Zone attachment: DST gaps and overlaps (implemented)

`EventTiming.CreateTimed(startWallClock, endWallClock, zone)` stores the wall-clock times the user typed and
resolves both with NodaTime's `InZoneLeniently` mapping. The policy is deliberately simple, documented and
deterministic:

1. **Gap** (a wall-clock time that does not exist, e.g. 02:30 on a spring-forward day): the local time is
   shifted forward by the size of the gap — 02:30 becomes 03:30 in a one-hour zone, 02:15 becomes 02:45 in a
   thirty-minute zone. The event keeps its wall-clock *shape* and moves later, which is what a user means by
   "half past two".
2. **Overlap** (a wall-clock time that happens twice, e.g. 01:30 on a fall-back day): the earlier offset wins,
   so 01:30 is the first pass through that time. This is `InZoneLeniently`'s rule and is asserted explicitly.
3. **Repair**: if the two lenient mappings would produce an end at or before the start (possible when both ends
   fall inside the same gap), the end is recomputed as `start + intended wall-clock duration`. A 30-minute
   event never becomes a zero-length or negative event. This is the only place TEMPO adjusts a resolved
   instant, and it preserves duration rather than inventing a new end time.
4. **Elapsed time is real time.** An event from 01:30 to 03:30 on a spring-forward day lasts one hour, not
   two. Midnight to midnight across a spring-forward day lasts 23 hours. Both ends keep the same `DateTimeZone`,
   so an event that crosses a transition has two different offsets and one correct duration.

Zone lookups go through `DateTimeZoneProviders.Tzdb` and a missing zone is a rejected record with a diagnostic,
never a fallback to UTC.

### Reminders and the nullable column invariant

Today there is no reminder column anywhere in the schema: `CalendarEvent` has no reminder field, and
`ReminderOption(Label, int? MinutesBefore)` is the editor's choice; the domain stores `EventReminder`, an
offset in minutes. The invariant is that a reminder is an **offset**, not a display string:
`MinutesBefore == null` means "no reminder", and the label is presentation-only and never persisted. A reminder
at zero minutes before is `0`, which is distinct from `null`; a single `0` sentinel would collapse the two cases
and fire a notification at the moment of creation. `EventReminder` rejects anything outside 0–28 days, and the
column `reminder_minutes` is nullable with the same meaning.

## Field mapping rules

| Source | Target | Rule | State |
|---|---|---|---|
| `UserEvent.IsAllDay = true` | `EventTiming.AllDay` | `Start.Date` to `End.Date`, **both inclusive**. No minus-one-day adjustment: the editor already writes the last day. | Implemented in `AllDaySpan` |
| `UserEvent.IsAllDay = false` | `EventTiming.Timed` | Attach the calendar's `DateTimeZone` to both wall-clock values with the gap/overlap policy above. | Implemented in `EventTiming.CreateTimed` |
| `CalendarEvent.Timing.AllDay` | draft | Date-only start; the draft's end is the day after the stored inclusive end, because the editor's end date is the last day it covers. | Implemented in `PersistentEventStore` |
| `CalendarEvent.Timing.Timed` | draft | Started in the event's stored zone, so the wall clock the user typed is the wall clock they get back. | Implemented in `PersistentEventStore` |
| `Description` | `Notes` | One name in storage (`Notes`); the draft property keeps the UI's word. | Implemented in `PersistentEventStore` |
| `Calendar.Name/Palette` | `CalendarId` | Resolved through `CalendarCatalog` by name; an unmatched name keeps the existing id rather than inventing one. | Implemented |
| `ReminderOption` | `EventReminder` | The offset in minutes, not a display string; `NULL` = none; `0` = at the time of the event. | Implemented |
| `ColorIndex` | `ColorHex` | Palette index ↔ `#RRGGBB`; `NULL` means the event follows its calendar. | Implemented |

## Compatibility requirements

- Existing SQLite databases must open, migrate and read without loss. Migration adds nullable columns only,
  backfills reminder/colour as null, and keeps `timing_kind` as the discriminator.
- The persisted time model does not change: UTC milliseconds plus IANA zone id. No API or file-format change.
- Public behaviour is unchanged: the same drag, resize, edit, duplicate and delete actions produce the same
  visible result on the same screen.
- Sample data stays deterministic and identical in appearance, so `YearTests` and `SampleEventTests` keep
  passing meaning unchanged.
- Migration `0002` has been reviewed against data preservation: nullable columns only, no rewrite, an online
  verified backup taken first, and a documented restore path. Migrating twice is a no-op. A database opened by
  an older build still reads, because the new columns are nullable.

## Migration status

The staged plan was designed so that each step was green on its own. What exists now:

1. **Model and schema — done.** `EventReminder`, `ColorHex`, `DeletedAt`, `Revision` and the partial `EventEdit`
   are in the domain; migration `0002` adds the nullable columns. Nothing existing is rewritten.
2. **The mapper — done.** `EventMapper` in `Tempo.Persistence.Sqlite` is the only place a row becomes an event
   or an event becomes a row, with round-trip tests over leap days, DST gaps and overlaps, multi-day all-day
   events and nullable fields.
3. **Writes — done.** The editor saves through `IEventDraftStore`; `PersistentEventStore` converts the draft,
   queues the write and reports a failure. Drag, resize, duplicate, recolour and delete take the same path.
4. **Reads — done at the boundary.** `EventProjection` builds the per-day rows the layouts draw from
   `CalendarEvent`, with `AllDaySpan` deciding the day count. `SampleEvent` survives as the layout's row type
   and as deterministic design data; it is no longer a storage shape.
5. **`UserEvent` retained — deliberate.** It is the editor's draft: wall-clock times, a palette index, a
   reminder option. Deleting it would bind controls directly to persisted types. It is constructed by the
   store's projection and consumed by the editor, never written to SQLite.
6. **Database wired — done.** `App` composes `PersistentEventStore` over `SqliteCalendarStore`, initialises off
   the UI thread, and runs the window with `includeSamples: false`. Seven integration tests cover create,
   restart, all-day extent, navigation beyond the cached window, delete, an unopenable database and calendar
   seeding.

## Testing strategy

- **Table-driven mapping tests**, one row per awkward case, asserting both directions where the mapping is
  meant to round-trip and the documented loss where it is not (for example a wall-clock time in a DST gap).
  `tests/Tempo.Domain.Tests/DstResolutionTests.cs` and `AllDayTests.cs` are the current set: ordinary times,
  spring-forward gap (one-hour and thirty-minute zones), overlap in both hemispheres, a range that crosses a
  transition, midnight-to-midnight across a transition, reversed or equal inputs, and a missing zone.
- **Splitter agreement.** `tests/Tempo.Desktop.Tests/EventStoreSplitTests.cs` asserts that the per-day split
  produces exactly the days `AllDaySpan` says the event occupies, including the final day of month-spanning and
  year-spanning events, and that a timed midnight-to-midnight event is not mistaken for an all-day event.
- **Golden round-trip.** For a set of real events: `draft → domain → persist → read → domain → draft` must
  produce an equal draft. This catches a field that only survives one hop.
- **Migration tests.** Open a database written by the previous version, run the migration, assert every row
  is still readable and unchanged in the fields that existed before. Add a checksum test for applied
  migrations once the runner records them (`docs/DATABASE.md` currently notes this gap).
- **Corrupt-record tests.** `tests/Tempo.Persistence.Sqlite.Tests/CorruptRecordTests.cs` proves that one bad
  row does not hide its neighbours and that `ScanEventsAsync` reports it.
- **Regression net.** The full suite stays green throughout; a stage that requires changing an existing
  assertion is a behaviour change and needs its own justification.
- **No performance regression.** Re-run `CalendarPageBenchmarks` before and after each stage; projection must
  not reintroduce the per-event allocations removed in Phase 4.

## Risks

| Risk | Mitigation |
|---|---|
| Silent data loss on all-day end dates | The inclusive rule is written down here, implemented once in `AllDaySpan`, and tested through the domain, the splitter and the SQLite mapper |
| Zone assignment changes what a user sees | Assign the calendar's zone, and test an event created near a DST boundary in a zone that observes it |
| The in-memory store is the only thing that currently works | Stage 6 is last; nothing depends on SQLite until the mapper has proven itself |
| Scope creep into recurrence and sync | Recurrence and sync stay out of scope; `EventReminder` is an offset list, not a scheduler |

## Non-goals

- Recurrence rules (RFC 5545) and the sync protocol.
- Replacing MVVM infrastructure or the drag/resize interaction model.
- Changing the on-disk format beyond nullable additive columns.
