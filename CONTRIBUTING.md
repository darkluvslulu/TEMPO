# Contributing

1. Fork, branch from `main`, keep PRs small and focused on one subsystem.
2. Build, format and test locally with the .NET 10 SDK:
   ```
   dotnet build Tempo.slnx -c Release
   dotnet format Tempo.slnx --verify-no-changes
   dotnet test Tempo.slnx -c Release
   ```
   The build treats warnings as errors and runs analyzers, so a local green build is what CI checks. If a rule
   is genuinely wrong for this codebase, change `.editorconfig` with a comment explaining why — do not sprinkle
   `#pragma warning disable` or `NoWarn`.
3. Respect dependency rules (`tests/Tempo.Architecture.Tests` enforces them).
4. New behaviour needs tests. Performance claims need BenchmarkDotNet results from a Release build with the
   hardware stated; never estimate numbers.
5. `main` requires a pull request with passing checks. Direct pushes are restricted, including for maintainers.
6. By contributing you agree your work is licensed under Apache-2.0.
