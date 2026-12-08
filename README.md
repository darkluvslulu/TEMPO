<div align="center">

# TEMPO

**Time, without the friction.**

A calm, frosted-glass calendar for Windows, built with C#, .NET 10 and Avalonia.

![.NET 10](https://img.shields.io/badge/.NET-10-6C4FD8?style=flat-square)
![Avalonia](https://img.shields.io/badge/Avalonia-11-6C4FD8?style=flat-square)
![License](https://img.shields.io/badge/license-Apache--2.0-6C4FD8?style=flat-square)
![Status](https://img.shields.io/badge/status-work%20in%20progress-B8A6F0?style=flat-square)

<img src="docs/screenshots/month.png" alt="TEMPO Month view" width="860">

</div>

> **Work in progress.** Events are now stored in a local SQLite database and survive a restart. Sync, recurrence
> and import/export are not built yet. See the [CHANGELOG](CHANGELOG.md) and [roadmap](docs/ROADMAP.md).
>
> **Verified builds.** With the .NET 10 SDK (10.0.404): `dotnet build -c Release` is warning-free, `dotnet test`
> passes 332 tests, `dotnet format --verify-no-changes` is clean, restores are lock-file pinned, the dependency
> audit is fail-closed, and no direct or transitive package has a known vulnerability.

## Highlights

- **Five views:** Day, Week, Month, Year and Agenda, with overlap-aware event layout.
- **Frosted-glass design system:** soft lavender light theme, tokens, vector icons and restrained motion that respects reduced-motion settings. See [DESIGN_SYSTEM.md](docs/DESIGN_SYSTEM.md).
- **Direct manipulation:** drag to reschedule, resize to change duration, Esc to cancel.
- **Full event editing:** double-click to edit, right-click menu, duplicate, recolour, move between calendars, delete with confirmation.
- **Stored locally:** events, calendars, reminders and colours live in SQLite under `%LOCALAPPDATA%/Tempo`, written off the UI thread and checked for readability at startup.
- **Global search:** Ctrl+F across titles, locations and notes, with highlighted matches.
- **Keyboard first:** Ctrl+N / F / T, Ctrl+1-5 for views, arrows, Esc, Enter, Delete.
- **Responsive:** adapts from 1000x600 up to large displays.

## Gallery

| Week | Year |
|:---:|:---:|
| <img src="docs/screenshots/week.png" width="420"> | <img src="docs/screenshots/year.png" width="420"> |
| **Agenda** | **Search** |
| <img src="docs/screenshots/agenda.png" width="420"> | <img src="docs/screenshots/search.png" width="420"> |
| **New event** | **Shortcuts** |
| <img src="docs/screenshots/new-event.png" width="420"> | <img src="docs/screenshots/shortcuts.png" width="420"> |

## Getting started

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet restore Tempo.slnx
dotnet build Tempo.slnx -c Release
dotnet test Tempo.slnx -c Release
dotnet run --project src/Tempo.Desktop
```

Before pushing, run the same gates CI runs:

```powershell
dotnet format Tempo.slnx --verify-no-changes
dotnet restore Tempo.slnx --locked-mode
dotnet run --project tools/Tempo.DependencyAudit -c Release -- --target Tempo.slnx
```

## Project layout

| Path | Purpose |
|---|---|
| `src/` | Subsystems: domain, persistence (SQLite), desktop UI |
| `tests/` | xUnit projects, including architecture rules |
| `benchmarks/` | BenchmarkDotNet baseline |
| `tools/` | Build-time gates: the fail-closed dependency audit |
| `docs/` | [Architecture](docs/ARCHITECTURE.md), [event model](docs/EVENT_MODEL.md), [design system](docs/DESIGN_SYSTEM.md), [performance](docs/PERFORMANCE.md), [database](docs/DATABASE.md), [security](docs/SECURITY.md), [dependencies](docs/DEPENDENCIES.md), [roadmap](docs/ROADMAP.md) |

## Not yet built

Recurrence, sync, ICS import/export, notifications and sharing. A repair tool for rows TEMPO cannot read, and a
migration history UI beyond the startup banner, are also outstanding.

## License

Apache-2.0.