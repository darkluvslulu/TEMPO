# Performance

## Objectives (targets, not guarantees)

In-memory mutation ≤ 0.1 ms; indexed lookup ≤ 0.1 ms; state publication ≤ 0.1 ms; UI response next frame; navigation p95 ≤ 16.7 ms; cached load p95 ≤ 100 ms.

## Measurement rules

In-memory mutation ≠ rendering ≠ durable persistence ≠ network sync; each is measured separately.

* Benchmark figures below cover view-model construction only — no window, no rendering, no GPU. They are the model half of "navigation p95 ≤ 16.7 ms", not the whole frame budget.
* Benchmarks report median (p50), p95, max and allocations (MemoryDiagnoser). p99 is available from BenchmarkDotNet's JSON/CSV percentile statistics, not the console table.
* Run in Release, on named hardware, and record the commit hash with the numbers.

## Measured results

Environment: Linux x64 (container), AMD64, .NET SDK 10.0.404, .NET 10.0.15 runtime, RyuJIT x86-64-v4,
`--job short` (3 warmup, 3 measured iterations). Commit: the one that introduces `CalendarPageBenchmarks`
(see `git log -- benchmarks/Tempo.Benchmarks/CalendarPageBenchmarks.cs`).

### Calendar page construction — before Phase 4

| View   | Mean       | Median     | P95        | Allocated  |
|------- |-----------:|-----------:|-----------:|-----------:|
| Day    |   4.791 us |   4.769 us |   4.832 us |    6.88 KB |
| Week   |  14.823 us |  14.864 us |  14.919 us |   28.79 KB |
| Month  |  61.829 us |  61.906 us |  62.245 us |  123.67 KB |
| Year   | 515.844 us | 515.832 us | 520.849 us | 1036.87 KB |
| Agenda |  59.071 us |  58.917 us |  60.493 us |  118.67 KB |

### Calendar page construction — after Phase 4

| View   | Mean      | Median    | P95       | Allocated | Change                     |
|------- |----------:|----------:|----------:|----------:|:---------------------------|
| Day    |  2.064 us |  2.076 us |  2.082 us |    5.2 KB | 2.3× faster, 24% less      |
| Week   | 11.850 us | 11.845 us | 11.921 us |   27.11 KB | 1.25× faster, 6% less      |
| Month  | 56.381 us | 56.060 us | 56.967 us |  121.99 KB | 1.10× faster, 1% less      |
| Year   | 87.903 us | 88.092 us | 89.828 us |  284.18 KB | 5.9× faster, 73% less      |
| Agenda | 56.021 us | 55.587 us | 56.855 us |  116.99 KB | 1.05× faster, 1% less      |

Warm in-process probe of the same constructor, 50 iterations per view: Year p95 fell from 2.357 ms to
0.594 ms, median from 1.395 ms to 0.554 ms. The cold-iteration probe is JIT-dominated and order-dependent,
so it is not a reliable comparison and is not reported here.

### What changed

1. **Year view no longer materialises events it never shows.** The Year grid renders one dot per day that
   has events, so it needs a set of dates, not 900 `EventItem` objects with layout, brushes and commands.
   It now projects event dates into a `HashSet<DateOnly>` straight from the source. This is the whole of the
   Year improvement: 1036.87 KB → 284.18 KB and 515 us → 88 us.
2. **Weekday headers and the hour gutter are computed once per page instead of in the constructor.**
   They are identical for every page, so Day and Week pages were paying to build 24 formatted hour labels
   and 7 weekday labels they might never bind to, twice (constructor plus any re-read). They are now lazy
   and cached on first read, which is why Day improved 2.3× despite being the smallest page.

Deliberately not changed: `SampleEventSource` still allocates a fresh list and a per-day scratch array
because it is visual-development fixture data, never used against real calendars; optimising it would
make the sample generator harder to read for no user-visible gain.

## Reproducing

```
dotnet run -c Release --project benchmarks/Tempo.Benchmarks -- --filter "*CalendarPageBenchmarks*" --exporters json markdown
dotnet run -c Release --project benchmarks/Tempo.Benchmarks -- --filter "*"
```

Then add hardware, OS, .NET version, commit hash and the p50/p95/p99/max/allocation table here.
