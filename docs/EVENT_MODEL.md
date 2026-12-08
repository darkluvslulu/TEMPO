# Event model consolidation — design

Status: **design only, not started.** No code has been migrated. This document exists so the migration can be
reviewed, sequenced and tested before anything moves, as the remediation brief requires.

## Why this document exists

TEMPO carries three representations of an event, written at different times for different purposes, and they
do not agree with each other. The desktop UI cannot survive that disagreement forever: today the editor writes
`UserEvent`, persistence writes `CalendarEvent`, and rendering reads `EventItem`, with hand-written glue in
between that silently drops fields. This is the design for collapsing them, plus the compatibility rules and
test plan that must exist before the first line of migration code is written.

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
`UpsertEventAsync`, `GetEventAsync`, `GetTimedEventsAsync`, `GetAllDayEventsAsync` only.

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

| Gap | Consequence |
|---|---|
| `UserEvent` has no zone, `CalendarEvent` requires one | Persisted events must be given a zone at save time; today nothing does, because nothing saves to SQLite |
| `UserEvent.IsAllDay` is a bool with times attached | All-day end semantics differ from `EventTiming.AllDay`'s inclusive `LocalDate` |
| `Description` vs `Notes` | Two names, two nullabilities, no mapping |
| Reminders, colour override, calendar identity | Exist only in the UI model; `CalendarEvent` cannot express them |
| `CalendarEvent.Edit` cannot change notes/location/calendar | Editing a persisted event is impossible without `with` expressions outside the model |
| No delete in the repository | `MainViewModel.RequestDelete` can only remove from the in-memory store |
| `SampleEvent` is the only `EventItem` input | Anything that becomes a real event must be dressed up as a sample first |

## Root cause

The domain model was designed for sync (zones, revisions, immutability) while the desktop model was designed
for a drag-and-drop prototype (wall-clock `DateTime`, UI-shaped options). Neither is wrong on its own; the
fault is that there is no boundary object between them, so every call site improvises. `CalendarService`,
which would be the natural home for that mapping, is unused.

## Target design

One model per layer, one explicit mapper, and a single write path.

```
UI actions ──► CalendarEvent (domain)  ──► ICalendarRepository (SQLite)
   ▲                    │
   └──── EventItem ◄────┘  (projection, rebuildable, no stored state)
```

1. **`CalendarEvent` is the only event model.** It gains the fields the UI genuinely needs and does not
   currently have, each added with a migration and a default so existing rows stay valid:
   - `Reminders`: `IReadOnlyList<EventReminder>` (offset + kind), empty default
   - `ColorOverride`: `int?`
   - `Edit` grows to cover notes, location, calendar and colour, still bumping `Revision` and `UpdatedAt`
2. **`UserEvent` is deleted** and replaced by a mapper in `Tempo.Application`:
   `EventMapper.ToDomain(UserEventDraft, CalendarId, DateTimeZone) -> CalendarEvent` and
   `EventMapper.ToDraft(CalendarEvent) -> UserEventDraft`. The draft type keeps `TimeOnly`/`DateOnly`
   fields because that is what a form edits; it is not persisted and never leaves the editor.
3. **`SampleEvent` becomes `CalendarEvent` fixtures**, or `SampleEventSource` is retired. Either way
   `EventItem` stops accepting `SampleEvent` and accepts a projection of `CalendarEvent`.
4. **Writes go through one path.** The desktop calls a single `IEventWriter` (implemented by the store, backed
   later by SQLite). It performs the mapping, applies the zone, and never exposes an event that has not been
   through the mapper. Deletes are added to `ICalendarRepository` as a soft delete column so sync can see them.

### Field mapping rules (must be written before code)

| Source | Target | Rule |
|---|---|---|
| `UserEvent.IsAllDay = true` | `EventTiming.AllDay` | Start date = `Start.Date`, end = `End.Date` minus one day when `End` is exactly midnight, otherwise `End.Date`. This mirrors the rule already used in `InMemoryEventStore` when splitting multi-day events, so the two agree. |
| `UserEvent.IsAllDay = false` | `EventTiming.Timed` | Attach the calendar's `DateTimeZone` to both wall-clock values. DST gaps: a time that does not exist is shifted forward to the first valid instant; ambiguous times resolve to the earlier offset. Both need tests. |
| `CalendarEvent.Timing.AllDay` | draft | `DateOnly` fields, time portion zeroed, `IsAllDay = true`. |
| `CalendarEvent.Timing.Timed` | draft | `.LocalDateTime` from the stored zone, rejecting a wall-clock value that does not round-trip. |
| `Description` | `Notes` | One name. Keep `Notes` in the domain; rename the UI property in the same commit so the mapping is not hidden. |
| `Calendar.Name/Palette` | `CalendarId` | Resolve via the calendar table; an unknown name is an error, never a silent default. |
| `ReminderOption` | `EventReminder` | Store the offset in seconds, not a display string. |
| `ColorIndex` | `ColorOverride` | Same meaning, renamed. |

### Compatibility requirements

- Existing SQLite databases must open, migrate and read without loss. Migration adds nullable columns only,
  backfills reminder/colour as null, and keeps `timing_kind` as the discriminator.
- The persisted time model does not change: UTC milliseconds plus IANA zone id. No API or file-format change.
- Public behaviour is unchanged: the same drag, resize, edit, duplicate and delete actions produce the same
  visible result on the same screen.
- Sample data stays deterministic and identical in appearance, so `YearTests` and `SampleEventTests` keep
  passing meaning unchanged.

### Staged migration

Each stage is a separate pull request, green on its own, with the old path deleted only after the new path
is proven.

1. **Add, don't replace.** Add `Reminders`, `ColorOverride`, delete support and the wider `Edit` to
   `CalendarEvent`, plus migration `0002`. Cover with domain and persistence tests. Nothing uses them yet.
2. **Introduce the mapper.** Add `UserEventDraft` and `EventMapper` in `Tempo.Application`, with round-trip
   property tests over a table of awkward cases (leap day, DST gap, DST overlap, all-day single day,
   all-day multi-day ending at midnight, event spanning a year boundary).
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

- **Table-driven mapping tests.** One row per awkward case, asserting both directions where the mapping is
  meant to round-trip, and asserting the documented loss where it is not (for example a wall-clock time in a
  DST gap).
- **Golden round-trip.** For a set of real events: `draft → domain → persist → read → domain → draft` must
  produce an equal draft. This catches a field that only survives one hop.
- **Migration tests.** Open a database written by the previous version, run the migration, assert every row
  is still readable and unchanged in the fields that existed before. Add a checksum test for applied
  migrations once the runner records them (`docs/DATABASE.md` currently notes this gap).
- **Regression net before refactor.** The existing 193 tests plus the navigation round-trip suite stay green
  throughout; a stage that requires changing an existing assertion is a behaviour change and needs its own
  justification.
- **No performance regression.** Re-run `CalendarPageBenchmarks` before and after each stage; projection must
  not reintroduce the per-event allocations removed in Phase 4.

## Risks

| Risk | Mitigation |
|---|---|
| Silent data loss on all-day end dates | The midnight rule is written down, tested in both directions, and shared with the store's existing splitter |
| Zone assignment changes what a user sees | Assign the calendar's zone, and test an event created near a DST boundary in a zone that observes it |
| The in-memory store is the only thing that currently works | Stage 6 is last; nothing depends on SQLite until the mapper has proven itself |
| Scope creep into recurrence and sync | Recurrence and sync stay out of scope; `EventReminder` is an offset list, not a scheduler |

## Non-goals

- Recurrence rules (RFC 5545) and the sync protocol.
- Replacing MVVM infrastructure or the drag/resize interaction model.
- Changing the on-disk format beyond nullable additive columns.
