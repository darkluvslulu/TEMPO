using NodaTime;
using Tempo.Desktop.Sample;
using Tempo.Domain;

namespace Tempo.Desktop.State;

/// <summary>
/// Turns a stored event into the per-day rows the calendar views draw. Multi-day events become one row per
/// visible day so Month, Week and Agenda need no special cases, and the all-day rule stays where it belongs:
/// <see cref="AllDaySpan"/> decides which days an all-day event occupies. A timed event ending exactly at
/// midnight belongs to the previous day, and only the explicit timing decides that — never a midnight value.
/// </summary>
public static class EventProjection
{
    public static IReadOnlyList<SampleEvent> Expand(CalendarEvent calendarEvent, DateOnly from, DateOnly toInclusive, int palette)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        var result = new List<SampleEvent>();
        var windowFrom = new LocalDate(from.Year, from.Month, from.Day);
        var windowTo = new LocalDate(toInclusive.Year, toInclusive.Month, toInclusive.Day);

        switch (calendarEvent.Timing)
        {
            case EventTiming.AllDay allDay:
                foreach (var day in AllDaySpan.Days(allDay.Start, allDay.EndInclusive, windowFrom, windowTo))
                {
                    var d = new DateOnly(day.Year, day.Month, day.Day);
                    result.Add(Row(calendarEvent, d, TimeOnly.MinValue, TimeOnly.MinValue, true, palette));
                }

                break;

            case EventTiming.Timed timed:
                var first = ToDate(timed.Start);
                var last = ToDate(timed.End);
                if (last > first && timed.End.TimeOfDay == LocalTime.Midnight) last = last.PlusDays(-1);

                for (var d = first < windowFrom ? windowFrom : first; d <= last && d <= windowTo; d = d.PlusDays(1))
                {
                    var day = new DateOnly(d.Year, d.Month, d.Day);
                    var start = d == first ? timed.Start.TimeOfDay : LocalTime.Midnight;
                    var end = d != last ? new LocalTime(23, 59) : timed.End.TimeOfDay;
                    result.Add(Row(calendarEvent, day, new TimeOnly(start.Hour, start.Minute), new TimeOnly(end.Hour, end.Minute), false, palette));
                }

                break;
        }

        return result;
    }

    /// <summary>One row for the event's first day; used by search, which lists events rather than days.</summary>
    public static SampleEvent First(CalendarEvent calendarEvent, int palette)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        return calendarEvent.Timing switch
        {
            EventTiming.AllDay allDay => Row(calendarEvent, ToDate(allDay.Start), TimeOnly.MinValue, TimeOnly.MinValue, true, palette),
            EventTiming.Timed timed => Row(calendarEvent, new DateOnly(timed.Start.Year, timed.Start.Month, timed.Start.Day),
                new TimeOnly(timed.Start.Hour, timed.Start.Minute), new TimeOnly(timed.End.Hour, timed.End.Minute), false, palette),
            _ => throw new ArgumentException("Unknown event timing.", nameof(calendarEvent))
        };
    }

    private static LocalDate ToDate(ZonedDateTime value) => new(value.Year, value.Month, value.Day);

    private static DateOnly ToDate(LocalDate value) => new(value.Year, value.Month, value.Day);

    private static SampleEvent Row(CalendarEvent source, DateOnly date, TimeOnly start, TimeOnly end, bool isAllDay, int palette) =>
        new(source.Title, date, start, end, isAllDay, palette,
            source.Id.Value, source.Location ?? string.Empty, source.Notes ?? string.Empty);
}
