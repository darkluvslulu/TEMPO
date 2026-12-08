# Dependency management

Versions live only in `Directory.Packages.props` (central package management, transitive pinning enabled).
NuGet Audit runs on restore for direct **and** transitive packages (`NuGetAuditMode=all`, level `low`).
CI runs `scripts/audit-deps.ps1`, which fails on any reported vulnerability. `scripts/dependency-report.ps1` writes the full tree, vulnerable, deprecated and outdated lists for manual review.

## Change log (milestone 1.1 security pass)

> Status: **verified.** Restore, Release build (zero warnings), 193 tests and `dotnet format --verify-no-changes`
> all pass with .NET SDK 10.0.404, and `dotnet list Tempo.slnx package --vulnerable --include-transitive`
> reports no vulnerable package. The runtime test `NativeSqlite_IsAtLeast_3_50_2` asserts the native engine
> version.

### 1. NU1903 — SQLitePCLRaw.lib.e_sqlite3 2.1.11 (GHSA-2m69-gcr7-jv3q, CVE-2025-6965)
- **Cause:** `Microsoft.Data.Sqlite` 10.0.x depends on `SQLitePCLRaw.bundle_e_sqlite3` 2.1.11, which pulls `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 containing SQLite < 3.50.2 (memory corruption via aggregate-term overflow, per the advisory).
- **Why not a simple upgrade:** 2.1.11 is the final release of `lib.e_sqlite3`; the package is deprecated and has no patched version. In SQLitePCLRaw 3.0 the native package was renamed `SourceGear.sqlite3`, versioned by the SQLite engine version.
- **Why not suppress:** `NoWarn`/`NuGetAuditSuppress` would leave the vulnerable native binary in the app. Rejected.
- **Why not override only the lib package:** there is no higher `lib.e_sqlite3` to override to.
- **Change:**
  - `Microsoft.Data.Sqlite` → `Microsoft.Data.Sqlite.Core` 10.0.0 (same API; no bundled native engine).
  - Add `SQLitePCLRaw.config.e_sqlite3` 3.0.1 (provider configuration, no native lib).
  - Add `SourceGear.sqlite3` 3.50.3 (native engine, SQLite ≥ 3.50.2).
  - `SqliteConnectionFactory` calls `SQLitePCL.Batteries_V2.Init()` once (required with the Core package).
  - Regression test `NativeSqlite_IsAtLeast_3_50_2` asserts `sqlite_version()` at runtime.
- **Documented upstream route:** pairing `SQLitePCLRaw.config.e_sqlite3` with a separately versioned native package is the approach recommended in the SQLitePCLRaw 3.0 release notes. Future SQLite fixes then need only a `SourceGear.sqlite3` bump.
- **Risks to verify:** `Microsoft.Data.Sqlite.Core` 10.0.0 is compiled against SQLitePCLRaw.core 2.1.x while the config package brings core 3.0.x (release notes: no code changes in core). The new test and the existing persistence tests exercise this path. Also confirm a newer `SourceGear.sqlite3` is not available (`dotnet list package --outdated`) and whether 3.50.3 carries any later SQLite advisory.

### 2. Tmds.DBus.Protocol 0.21.2 (GHSA-xrw6-gwf8-vvr9, CVE-2026-39959, CVSS 7.1)
- **Cause:** transitive dependency of Avalonia's FreeDesktop (Linux D-Bus) integration. Malicious peers on a D-Bus bus can spoof signals, exhaust file descriptors, or crash the app. Runtime impact is on Linux builds; the Windows-first app does not use D-Bus, but the package is still in the restore graph and the Linux build should be safe.
- **Fix:** `Tmds.DBus.Protocol` 0.21.3 is the patched backport on the same 0.21.x line (0.92.0 is the other fixed line; not used, to avoid a large API jump under Avalonia).
- **Change:** `PackageVersion Include="Tmds.DBus.Protocol" Version="0.21.3"` with `CentralPackageTransitivePinningEnabled=true`, so the pin overrides the transitive 0.21.2 without adding a direct reference.
- **Compatibility:** 0.21.3 is a patch release within the line Avalonia 11.3.x already resolves to. Confirm with `dotnet list package --include-transitive` that 0.21.3 is selected and that restore reports no NU1605 downgrade or NU1107 conflict.

### 3. Full dependency tree
Inspected with `dotnet list Tempo.slnx package --include-transitive` against the live NuGet feed. No vulnerable
package remains, direct or transitive. `Tmds.DBus.Protocol` resolves to the pinned 0.21.3 and restore reports
no NU1605 downgrade or NU1107 conflict.

### 3a. Deliberately deferred upgrades

| Package | In use | Available | Why not now |
|---|---|---|---|
| Avalonia (+ Desktop, Themes.Fluent, Fonts.Inter) | 11.3.6 | 12.x | A major version with breaking changes across controls, styles and the rendering pipeline. It needs its own branch, screenshot comparison of every view, and a re-run of the contrast tests. Not a drive-by change. |
| NodaTime | 3.2.2 | 3.3.x | Minor; low risk, but it touches every timing type. Bundle it with the event-model work so the timing tests are re-run once. |
| SourceGear.sqlite3 | 3.50.3 | 3.55.0 | Safe to bump and recommended next: the SQLite engine version is the security surface. Requires re-running the persistence tests and the native-version test's floor. |
| Microsoft.NET.Test.Sdk | 17.14.1 | 18.x | Test host major version; no functional need. |
| xunit.runner.visualstudio | 3.1.4 | 4.x | Runner major version; pair it with a test SDK bump. |

`Serilog.Sinks.Console` is referenced in `Directory.Packages.props` but no project uses it; drop it with the
next dependency commit rather than leaving an unused package version in central management.

### 4. Audit policy
`NuGetAuditMode=all`, `NuGetAuditLevel=low`; CI fails on any vulnerability. Suppressions require an entry here naming the advisory, the reason and a review date.
