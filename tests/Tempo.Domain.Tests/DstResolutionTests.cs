using NodaTime;
using Tempo.Domain;

namespace Tempo.Domain.Tests;

/// <summary>
/// P0 calendar correctness: wall-clock times that do not exist, or that exist twice, must resolve to one
/// documented instant — deterministically, using NodaTime's mapping rules rather than hand-written arithmetic.
/// </summary>
public class DstResolutionTests
{
    private static readonly DateTimeZone NewYork = DateTimeZoneProviders.Tzdb["America/New_York"];
    private static readonly DateTimeZone Sydney = DateTimeZoneProviders.Tzdb["Australia/Sydney"];
    private static readonly DateTimeZone LordHowe = DateTimeZoneProviders.Tzdb["Australia/Lord_Howe"];

    private static LocalDateTime At(int month, int day, int hour, int minute) => new(2026, month, day, hour, minute);

    [Fact]
    public void OrdinaryWallClockTimes_ResolveToTheSameLocalTimes()
    {
        var timing = EventTiming.CreateTimed(At(6, 1, 9, 0), At(6, 1, 10, 0), NewYork);

        Assert.Equal(At(6, 1, 9, 0), timing.Start.LocalDateTime);
        Assert.Equal(At(6, 1, 10, 0), timing.End.LocalDateTime);
        Assert.Equal(Duration.FromHours(1), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void SpringForwardGap_StartMovesForwardByTheGapLength()
    {
        // 02:00 -> 03:00 on 2026-03-08 in New York: 02:15 does not exist and moves to 03:15.
        var timing = EventTiming.CreateTimed(At(3, 8, 2, 15), At(3, 8, 4, 0), NewYork);

        Assert.Equal(At(3, 8, 3, 15), timing.Start.LocalDateTime);
        Assert.Equal(At(3, 8, 4, 0), timing.End.LocalDateTime);
        Assert.Equal(Duration.FromMinutes(45), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void GapCannotInvertTheRange_TheIntendedDurationIsKept()
    {
        // Both ends sit inside 02:00-03:00, which does not exist. A naive lenient mapping would produce
        // 03:30 -> 03:00 (an inverted, invalid range); the policy keeps the 30-minute duration instead.
        var timing = EventTiming.CreateTimed(At(3, 8, 2, 30), At(3, 8, 3, 0), NewYork);

        Assert.Equal(At(3, 8, 3, 30), timing.Start.LocalDateTime);
        Assert.Equal(At(3, 8, 4, 0), timing.End.LocalDateTime);
        Assert.Equal(Duration.FromMinutes(30), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void HalfHourDstGap_AlsoKeepsADeterministicDuration()
    {
        // Lord Howe moves by 30 minutes; a 30-minute event inside the gap must still be a 30-minute event.
        var start = new LocalDateTime(2026, 10, 4, 2, 15);
        var end = new LocalDateTime(2026, 10, 4, 2, 45);

        var timing = EventTiming.CreateTimed(start, end, LordHowe);

        Assert.Equal(Duration.FromMinutes(30), timing.End.ToInstant() - timing.Start.ToInstant());
        Assert.True(timing.End.ToInstant() > timing.Start.ToInstant());
    }

    [Fact]
    public void FallBackOverlap_TakesTheEarlierOffset()
    {
        // 02:00 -> 01:00 on 2026-11-01: 01:30 happens twice; the earlier (EDT, -04:00) instant wins.
        var timing = EventTiming.CreateTimed(At(11, 1, 1, 30), At(11, 1, 2, 30), NewYork);

        Assert.Equal(Offset.FromHours(-4), timing.Start.Offset);
        Assert.Equal(At(11, 1, 1, 30), timing.Start.LocalDateTime);
        Assert.Equal(Duration.FromHours(2), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void SouthernHemisphereOverlap_TakesTheEarlierOffset()
    {
        // Sydney falls back on 2026-04-05 at 03:00 to 02:00; the earlier offset is +11:00.
        var start = new LocalDateTime(2026, 4, 5, 2, 30);
        var timing = EventTiming.CreateTimed(start, new LocalDateTime(2026, 4, 5, 3, 30), Sydney);

        Assert.Equal(Offset.FromHours(11), timing.Start.Offset);
    }

    [Fact]
    public void EventCrossingATransition_HasRealElapsedTimeAndTwoOffsets()
    {
        // 01:30 EST -> 03:30 EDT is one real hour, not two.
        var timing = EventTiming.CreateTimed(At(3, 8, 1, 30), At(3, 8, 3, 30), NewYork);

        Assert.Equal(Offset.FromHours(-5), timing.Start.Offset);
        Assert.Equal(Offset.FromHours(-4), timing.End.Offset);
        Assert.Equal(Duration.FromHours(1), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void MidnightToMidnightAcrossSpringForward_IsTwentyThreeHours()
    {
        var timing = EventTiming.CreateTimed(At(3, 8, 0, 0), At(3, 9, 0, 0), NewYork);

        Assert.Equal(Duration.FromHours(23), timing.End.ToInstant() - timing.Start.ToInstant());
    }

    [Fact]
    public void ResolvedTiming_KeepsTheRequestedZone()
    {
        var timing = EventTiming.CreateTimed(At(6, 1, 9, 0), At(6, 1, 10, 0), Sydney);

        Assert.Equal("Australia/Sydney", timing.Start.Zone.Id);
        Assert.Equal("Australia/Sydney", timing.End.Zone.Id);
        Assert.Equal(timing.Start.Zone, timing.End.Zone);
    }

    [Fact]
    public void InvalidOrMissingInputs_AreRejected()
    {
        Assert.Throws<ArgumentException>(() => EventTiming.CreateTimed(At(6, 1, 10, 0), At(6, 1, 10, 0), NewYork));
        Assert.Throws<ArgumentException>(() => EventTiming.CreateTimed(At(6, 1, 11, 0), At(6, 1, 10, 0), NewYork));
        Assert.Throws<ArgumentNullException>(() => EventTiming.CreateTimed(At(6, 1, 9, 0), At(6, 1, 10, 0), null!));
    }
}
