using NodaTime;

namespace Tempo.Domain;

/// <summary>
/// The one definition of an all-day event's extent: an inclusive start date and an inclusive end date.
/// Storage, splitting and rendering all use this type so they cannot disagree about whether the final day
/// belongs to the event.
/// </summary>
public static class AllDaySpan
{
    /// <summary>Number of calendar days the event occupies; always at least 1.</summary>
    public static int DayCount(LocalDate startInclusive, LocalDate endInclusive)
    {
        if (endInclusive < startInclusive)
            throw new ArgumentException("All-day end date must not precede the start date.", nameof(endInclusive));
        return Period.Between(startInclusive, endInclusive.PlusDays(1), PeriodUnits.Days).Days;
    }

    /// <summary>
    /// Every date the event occupies, in order, optionally clipped to a visible window.
    /// </summary>
    public static IEnumerable<LocalDate> Days(LocalDate startInclusive, LocalDate endInclusive, LocalDate? windowFrom = null, LocalDate? windowToInclusive = null)
    {
        _ = DayCount(startInclusive, endInclusive); // validates the range
        var from = windowFrom is { } w && w > startInclusive ? w : startInclusive;
        var to = windowToInclusive is { } t && t < endInclusive ? t : endInclusive;
        for (var day = from; day <= to; day = day.PlusDays(1))
            yield return day;
    }
}
