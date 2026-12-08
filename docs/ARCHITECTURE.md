# Architecture

## Principles
UI, business logic, persistence and network are strictly separated. Dependencies point inward toward `Tempo.Domain`. In-memory mutation, rendering, durable persistence and network sync are separate latency domains and are never conflated in measurements.

## Projects and allowed references
| Project | Role | May reference |
|---|---|---|
| Tempo.Domain | Models, ids, timing types (NodaTime only) | — |
| Tempo.Application | Services, repository abstractions | Domain |
| Tempo.Calendar | Calendar engine (placeholder) | Domain |
| Tempo.Recurrence | RFC 5545 recurrence (placeholder) | Domain |
| Tempo.State | In-memory state engine (placeholder) | Domain |
| Tempo.Persistence.Sqlite | SQLite repository, migrations | Domain, Application |
| Tempo.Sync.Protocol | Wire contracts (placeholder) | Domain |
| Tempo.Sync.Client | Outbox, WebSocket/REST client (placeholder) | Application, Sync.Protocol |
| Tempo.Diagnostics | Logging/perf diagnostics (placeholder) | — |
| Tempo.ImportExport | ICS (placeholder) | Domain |
| Tempo.Notifications | Reminders (placeholder) | Application |
| Tempo.Server | ASP.NET Core host (health endpoint only) | Domain, Sync.Protocol |
| Tempo.Desktop | Avalonia MVVM shell, composition root, event projection | Domain, Application, Persistence.Sqlite, Sync.Client, Diagnostics |

Rules are enforced by `Tempo.Architecture.Tests`, which reads the project list from `Tempo.slnx` rather than
a hand-maintained copy. Adding a project to the solution therefore fails the rule test until a human writes its
entry in `DependencyRuleTests.Allowed` and in the table above — an undeclared project is a violation, not an
unconstrained one. A rule for a project that is no longer in the solution also fails, so the table cannot drift
by omission. Test, tool and benchmark projects are outside the check by a documented policy (they exist to
verify the shipped projects and may reference any of them), not by silently skipping whatever is inconvenient.

## Where events live

`CalendarEvent` is the domain event and the only shape storage knows. `EventMapper` converts it to and from a
row; nothing else in the codebase writes SQL values. `UserEvent` is the editor's draft shape — wall-clock
`DateTime`, a palette index and a reminder option, which is what the controls bind to — and `SampleEvent` is the
per-day row the layouts draw.

The boundary between them is explicit:

- `ICalendarStore` (Application) is the storage contract: a window load, save, soft delete, calendars and a
  diagnostic scan, all in domain types. `SqliteCalendarStore` is the only implementation.
- `IEventDraftStore` (Desktop) is what the editor and the screen need: find, replace, remove, list. The
  in-memory store implements it for samples and tests; `PersistentEventStore` implements it over SQLite.
- `EventProjection` splits one event into the rows a view shows, using `AllDaySpan` for the all-day extent and
  the explicit timing kind — never a midnight value — to decide what crosses a day boundary.
- `CalendarCatalog` maps a stored calendar to a `CalendarOption` by name and seeds Personal, Work, Family and
  Health with the machine's TZDB zone on a new database.

`UserEvent` is deliberately still here. It is not a competing event model; it is the view model, and deleting
it would mean binding controls directly to persisted types. The fact that it survives does not weaken the rule
that persistence flows only through `EventMapper`. `docs/EVENT_MODEL.md` records which stages of the migration
are done.

## Failure handling

- **Reads report, they do not repair.** Repository reads return `QueryResult<T>` (items plus rejections), and
  `ScanEventsAsync` covers rows no range query would return. See [DATABASE.md](DATABASE.md).
- **Startup never blocks the UI thread.** The window is created first; migration, the diagnostic scan and the
  first window load run on the thread pool. A failure is stated in the window's status banner as well as the
  log: a database that cannot be opened must never present as an empty calendar.
- **Writes are queued, not fired blindly.** `PersistentEventStore` chains writes so they reach SQLite in the
  order the user made them, waits for them before reloading a window (a read that overtook the user's save
  would prune it from the cache), and reports a failure through the same banner.
- **A background load cannot replace the page the user is on.** Navigation bumps a generation counter; a load
  that finishes late is discarded.
- **Build gates fail closed.** The dependency audit distinguishes *clean* from *could not verify* and only the
  former is green; locked restores reject a version that changed without its lock file.

## Decisions
- **Time model:** all-day = `LocalDate` range (inclusive end, no zone); timed = `ZonedDateTime` start/end. Persisted as UTC milliseconds + IANA zone id, so the original zone survives. Millisecond storage truncates sub-ms precision (acceptable for calendar use; revisit if sync needs ticks).
- **Ids:** GUID value types, generated client-side to support offline creation.
- **Local revision vs server revision:** `CalendarEvent.Revision` is a local edit counter only. Server-assigned revisions are a sync concern (see SYNC_PROTOCOL.md).
- **MVVM:** hand-rolled `ViewModelBase` for now to minimise dependencies; revisit a toolkit when command volume grows.
- **Solution format:** `.slnx` (default in .NET 10).
- **Central package management** in `Directory.Packages.props`.
- **Centralised DB open:** every connection sets WAL, `synchronous=NORMAL`, foreign keys on. Pooling disabled for deterministic file release.
