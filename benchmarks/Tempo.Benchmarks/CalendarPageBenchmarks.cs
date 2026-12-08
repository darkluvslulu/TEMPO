using BenchmarkDotNet.Attributes;
using Tempo.Desktop.ViewModels;

namespace Tempo.Benchmarks;

/// <summary>
/// Cost of building one calendar page, which is what every navigation pays. Measures the view models only:
/// no window, no rendering and no GPU, so these numbers isolate model construction from draw cost.
/// </summary>
[MemoryDiagnoser]
public class CalendarPageBenchmarks
{
    private static readonly DateOnly Anchor = new(2026, 6, 15);
    private static readonly DateTime Noon = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Unspecified);

    [Params(CalendarViewMode.Year, CalendarViewMode.Month, CalendarViewMode.Week, CalendarViewMode.Day, CalendarViewMode.Agenda)]
    public CalendarViewMode Mode { get; set; }

    [Benchmark]
    public CalendarPageViewModel Build() => new(Mode, Anchor, Noon);
}
