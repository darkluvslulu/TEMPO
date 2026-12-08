using NodaTime;

namespace Tempo.Domain;

/// <summary>
/// Event time representation. All-day events use date-only values (no time zone, no instant); timed events
/// use zoned date-times so the original zone survives round-trips.
/// </summary>
public abstract record EventTiming
{
    private EventTiming() { }

    /// <summary>Start and end are inclusive calendar dates; see <see cref="AllDaySpan"/>.</summary>
    public sealed record AllDay(LocalDate Start, LocalDate EndInclusive) : EventTiming
    {
        /// <summary>Number of calendar days the event occupies, counting both ends.</summary>
        public int DayCount => AllDaySpan.DayCount(Start, EndInclusive);
    }

    public sealed record Timed(ZonedDateTime Start, ZonedDateTime End) : EventTiming;

    public static AllDay CreateAllDay(LocalDate start, LocalDate endInclusive)
    {
        if (endInclusive < start)
            throw new ArgumentException("All-day end date must not precede the start date.", nameof(endInclusive));
        return new AllDay(start, endInclusive);
    }

    public static Timed CreateTimed(ZonedDateTime start, ZonedDateTime end)
    {
        if (end.ToInstant() <= start.ToInstant())
            throw new ArgumentException("Timed event end must be after its start.", nameof(end));
        return new Timed(start, end);
    }

    /// <summary>
    /// Resolves wall-clock times to instants using a documented DST policy (see docs/EVENT_MODEL.md):
    /// a time inside a spring-forward gap moves forward by the gap length, an ambiguous fall-back time takes
    /// the earlier offset, and an event whose resolved end would land at or before its resolved start keeps
    /// its intended wall-clock duration instead of becoming invalid.
    /// </summary>
    /// <remarks>
    /// Both <c>InZoneLeniently</c> and the duration repair below are implemented by NodaTime; no time zone
    /// arithmetic is performed by hand.
    /// </remarks>
    public static Timed CreateTimed(LocalDateTime startWallClock, LocalDateTime endWallClock, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (endWallClock <= startWallClock)
            throw new ArgumentException("Timed event end must be after its start.", nameof(endWallClock));

        var start = startWallClock.InZoneLeniently(zone);
        var end = endWallClock.InZoneLeniently(zone);
        if (end.ToInstant() <= start.ToInstant())
        {
            var intended = Duration.FromTimeSpan(endWallClock.ToDateTimeUnspecified() - startWallClock.ToDateTimeUnspecified());
            end = start + intended;
        }

        return new Timed(start, end);
    }
}
