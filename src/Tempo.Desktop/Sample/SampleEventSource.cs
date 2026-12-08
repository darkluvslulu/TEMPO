namespace Tempo.Desktop.Sample;

public sealed record SampleEvent(string Title, DateOnly Date, TimeOnly Start, TimeOnly End, bool IsAllDay, int Palette, Guid? OwnerId = null,
    string Location = "", string Description = "");

/// <summary>Visual-development data only. Never backed by persistence or sync.</summary>
public interface ISampleEventSource
{
    IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive);
}

/// <summary>Deterministic per-date sample events, so navigating shows stable but varied days.</summary>
public sealed class SampleEventSource : ISampleEventSource
{
    private sealed record Template(string Title, int StartMinutes, int Duration, int Palette);

    private static readonly Template[] Pool =
    [
        new("Yoga", 7 * 60 + 30, 45, 1),
        new("Coffee with Sam", 8 * 60 + 30, 45, 4),
        new("Team standup", 9 * 60 + 30, 30, 5),
        new("Deep work", 10 * 60, 120, 0),
        new("Design review", 11 * 60, 60, 0),
        new("1:1 with Alex", 11 * 60 + 30, 30, 3),
        new("Lunch with Maya", 12 * 60 + 30, 60, 4),
        new("Focus time", 13 * 60, 90, 1),
        new("Client call", 14 * 60, 45, 3),
        new("Product sync", 14 * 60 + 30, 60, 5),
        new("Planning session", 15 * 60 + 30, 90, 3),
        new("Dentist", 16 * 60, 60, 2),
        new("Gym", 18 * 60, 60, 1),
        new("Dinner", 19 * 60 + 30, 90, 2),
        new("Book club", 20 * 60, 90, 0),
    ];

    private static readonly int[] WeekendPool = [0, 1, 6, 12, 13, 14];

    private static readonly (string Title, int Palette)[] AllDay =
    [
        ("Design offsite", 0), ("Public holiday", 1), ("Maya's birthday", 2),
        ("Conference", 3), ("Travel", 4), ("Quarterly planning", 5),
    ];

    public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive)
    {
        var result = new List<SampleEvent>();
        for (var d = from; d <= toInclusive; d = d.AddDays(1))
        {
            var day = d.DayNumber;
            var weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            if (Mix(day, 99) % 7 == 0)
            {
                var a = AllDay[Mix(day, 98) % AllDay.Length];
                result.Add(new SampleEvent(a.Title, d, TimeOnly.MinValue, TimeOnly.MinValue, true, a.Palette));
            }

            var count = weekend ? Mix(day, 1) % 3 : 2 + Mix(day, 1) % 3;
            var pool = weekend ? WeekendPool : Enumerable.Range(0, Pool.Length).ToArray();
            var used = new HashSet<int>();
            var cursor = Mix(day, 2) % pool.Length;
            for (var i = 0; i < count; i++)
            {
                while (!used.Add(pool[cursor % pool.Length])) cursor++;
                var t = Pool[pool[cursor % pool.Length]];
                cursor += 1 + Mix(day, 3 + i) % 3;
                var start = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(t.StartMinutes));
                result.Add(new SampleEvent(t.Title, d, start, start.AddMinutes(t.Duration), false, t.Palette));
            }
        }
        return result;
    }

    private static int Mix(int day, int salt)
    {
        unchecked
        {
            var h = (uint)(day * 2654435761u) ^ (uint)(salt * 40503u);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (int)(h & 0x7FFFFFFF);
        }
    }
}
