# Event model consolidation

Status: **model rules implemented; storage migration in progress.**

The timing rules below are implemented, enforced by tests and are now the single authority for every layer that
touches a date: `Tempo.Domain/AllDaySpan.cs`, `Tempo.Domain/EventTiming.cs`, the SQLite mapper in
`Tempo.Persistence.Sqlite/SqliteCalendarRepository.cs` and the desktop splitter in
`Tempo.Desktop/State/InMemoryEventStore.cs`. The remaining consolidation (deleting `UserEvent`, projecting
`EventItem` from `CalendarEvent`, wiring the store to SQLite) is staged and not yet done; each stage is named
in "Staged migration" with its current state.

## Why this document exists

TEMPO carries three representations of an event, written at different times for different purposes, and they
did not agree with each other. The desktop UI cannot survive that disagreement forever: today the editor writes
`UserEvent`, persistence writes `CalendarEvent`, and rendering reads `EventItem`, with hand-written glue in
between that silently drops fields. This document records the compatibility rules, what is now implemented, and
the order the rest must be migrated in.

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

Mutation surface: `Create(...)` and `Edit(title, timing, now)`. There is no `Edit` for notes, location,
calendar or colour, and `ICalendarRepository` has no delete — `AddCalendarAsync`, `GetCalendarsAsync`,
`UpsertEventAsync`, `GetEventAsync`, `GetTimedEventsAsync`, `GetAllDayEventsAsync`, `ScanEventsAsync` only.

### 2. `UserEvent` — `Tempo.Desktop/State/InMemoryEventStore.cs`

What the editor actually produces and the store holds. `DateTime`, wall-clock, no zone, no revision.

| Field | Type | Notes |
|---|---|---|
| `Title`, `Start`, `End` | `string`, `DateTime`, `DateTime` | |
| `IsAllDay` | `bool` | a flag, not a union, so an all-day event still carries a time of day |
| `Calendar` | `CalendarOption` | UI-shaped: label + palette index, not a `CalendarId` |
| `Location`, `Description` | `string` | never null, so "no location" and "empty location" are indistinguishable |
| `Reminder` | `ReminderOption` | UI-shaped: label + offset; `CalendarEvent` has no reminder field at all |
| `Id` | `Guid` | |
| `ColorIndex` | `int?` | per-event colour override; `CalendarEvent` has no equivalent |

### 3. `SampleEvent` — `Tempo.Desktop/Sample/SampleEventSource.cs`

Fixture data for visual development, and the only input `EventItem` accepts. `DateOnly`, `TimeOnly`, plus
`Palette`, optional `OwnerId`, `Location`, `Description`.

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
`ReminderOption(Label, int? MinutesBefore)` lives only in the desktop store and editor. The invariant that
already holds, and that the eventual migration must preserve, is that a reminder is an **offset**, not a
display string: `MinutesBefore == null` means "no reminder", and the label is presentation-only and never
persisted. A reminder at zero minutes before is therefore `0`, which is distinct from `null` — a single `0`
sentinel would collapse the two cases and fire a notification at the moment of creation.

When stage 1 adds the columns, the rule is: `reminder_offset_seconds` and `reminder_kind` are **either both
`NULL` or both non-`NULL`**; a half-populated pair is rejected with `MissingField` rather than half-applied,
matching the existing reject-and-report policy for every other unreadable row. Until then the editor's
`ReminderOption("None", null)` is the only representation of "no reminder" and it never reaches storage.

## Field mapping rules

| Source | Target | Rule | State |
|---|---|---|---|
| `UserEvent.IsAllDay = true` | `EventTiming.AllDay` | `Start.Date` to `End.Date`, **both inclusive**. No minus-one-day adjustment: the editor already writes the last day. | Implemented in `AllDaySpan` |
| `UserEvent.IsAllDay = false` | `EventTiming.Timed` | Attach the calendar's `DateTimeZone` to both wall-clock values with the gap/overlap policy above. | Implemented in `EventTiming.CreateTimed` |
| `CalendarEvent.Timing.AllDay` | draft | `DateOnly` fields, time portion zeroed, `IsAllDay = true`. | Stage 2 |
| `CalendarEvent.Timing.Timed` | draft | `.LocalDateTime` from the stored zone, rejecting a wall-clock value that does not round-trip. | Stage 2 |
| `Description` | `Notes` | One name. Keep `Notes` in the domain; rename the UI property in the same commit so the mapping is not hidden. | Stage 3 |
| `Calendar.Name/Palette` | `CalendarId` | Resolve via the calendar table; an unknown name is an error, never a silent default. | Stage 2 |
| `ReminderOption` | `EventReminder` | Store the offset in seconds, not a display string; `NULL` = none; offset and kind are both-or-neither. | Stage 1 |
| `ColorIndex` | `ColorOverride` | Same meaning, renamed. | Stage 1 |

## Compatibility requirements

- Existing SQLite databases must open, migrate and read without loss. Migration adds nullable columns only,
  backfills reminder/colour as null, and keeps `timing_kind` as the discriminator.
- The persisted time model does not change: UTC milliseconds plus IANA zone id. No API or file-format change.
- Public behaviour is unchanged: the same drag, resize, edit, duplicate and delete actions produce the same
  visible result on the same screen.
- Sample data stays deterministic and identical in appearance, so `YearTests` and `SampleEventTests` keep
  passing meaning unchanged.
- **No migration is written until data preservation and rollback have been reviewed**, including what happens
  to a database that is migrated twice, migrated with a partially applied migration, or opened by an older
  build.

## Staged migration

Each stage is a separate commit, green on its own, with the old path deleted only after the new path is proven.

1. **Add, don't replace.** Add `Reminders`, `ColorOverride`, delete support and the wider `Edit` to
   `CalendarEvent`, plus migration `0002`. Cover with domain and persistence tests. Nothing uses them yet.
   *Not started — blocked on the migration review above.*
2. **Introduce the mapper.** Add `UserEventDraft` and `EventMapper` in `Tempo.Application`, with round-trip
   property tests over a table of awkward cases (leap day, DST gap, DST overlap, all-day single day,
   all-day multi-day ending at midnight, event spanning a year boundary). *Not started; the timing primitives
   it depends on are done.*
3. **Move writes.** Route `EventEditorViewModel.Save`, `MainViewModel.RequestDelete`, drag/resize and
   duplicate through the mapper and a single writer interface. `UserEvent` still exists but is only
   constructed by the mapper.
4. **Move reads.** Project `EventItem` from `CalendarEvent`. `ISampleEventSource` returns `CalendarEvent`;
   `SampleEvent` is either deleted or reduced to a private fixture builder.
5. **Delete the old path.** Remove `UserEvent` and any leftover mapping code. If anything still needs it,
   that is a signal the design is incomplete, not a reason to keep both.
6. **Wire the database.** Point the store at `ICalendarRepository`, delete the in-memory default from the
   composition root, and add one end-to-end test that creates, edits and deletes an event across a restart.

Stages 1–2 are additive and safe. Stage 3 is the point of no return for the editor and needs the most
review. Stage 6 must not start before stages 1–5 are in `main`.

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
