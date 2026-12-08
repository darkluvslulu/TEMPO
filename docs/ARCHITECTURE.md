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

The event model is the one place where these layers still disagree: `CalendarEvent` (domain), `UserEvent`
(desktop store) and `SampleEvent` (fixtures) are three shapes for the same thing, with no mapper between them.
The timing rules that make them disagree — all-day inclusivity and DST resolution — are now implemented once in
`Tempo.Domain` and shared by the domain, the SQLite mapper and the desktop splitter; [EVENT_MODEL.md](EVENT_MODEL.md)
records the contract and the staged migration that removes the remaining duplication.

## Failure handling

- **Reads report, they do not repair.** Repository reads return `QueryResult<T>` (items plus rejections), and
  `ScanEventsAsync` covers rows no range query would return. See [DATABASE.md](DATABASE.md).
- **Startup never blocks the UI thread.** The window is created first; migration and the diagnostic scan run on
  the thread pool and are logged with their outcome, including "running without persistence" when they fail.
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
