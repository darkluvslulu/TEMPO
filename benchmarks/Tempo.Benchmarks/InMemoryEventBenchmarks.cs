using BenchmarkDotNet.Attributes;
using NodaTime;
using Tempo.Domain;

namespace Tempo.Benchmarks;

/// <summary>
/// Baseline only: measures a plain Dictionary lookup and a record "with" mutation over domain events.
/// This is NOT the future in-memory state engine and says nothing about rendering, persistence or sync.
/// </summary>
[MemoryDiagnoser]
public class InMemoryEventBenchmarks
{
    [Params(1_000, 100_000)]
    public int EventCount { get; set; }

    private Dictionary<EventId, CalendarEvent> _events = null!;
    private EventId _target;
    private CalendarEvent _targetEvent = null!;
    private Instant _now;

    [GlobalSetup]
    public void Setup()
    {
        var zone = DateTimeZoneProviders.Tzdb["UTC"];
        var cal = CalendarId.New();
        _now = Instant.FromUnixTimeSeconds(1_800_000_000);
        _events = new Dictionary<EventId, CalendarEvent>(EventCount);
        var start = new LocalDateTime(2026, 1, 1, 9, 0).InZoneStrictly(zone);
        var timing = EventTiming.CreateTimed(start, start.PlusHours(1));
        for (var i = 0; i < EventCount; i++)
        {
            var ev = CalendarEvent.Create(cal, "Event " + i, timing, _now);
            _events[ev.Id] = ev;
            if (i == EventCount / 2) { _target = ev.Id; _targetEvent = ev; }
        }
    }

    [Benchmark]
    public CalendarEvent LookupById() => _events[_target];

    [Benchmark]
    public CalendarEvent MutateTitle() => _targetEvent.Edit("Renamed", null, _now);
}
