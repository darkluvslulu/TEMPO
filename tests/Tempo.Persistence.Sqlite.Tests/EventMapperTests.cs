using NodaTime;
using Tempo.Application;
using Tempo.Domain;
using Tempo.Persistence.Sqlite;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>
/// Round-trip tests for the one mapping boundary. Each test names a property that must survive storage;
/// a field that is written but never read back is the failure these tests exist to catch.
/// </summary>
public class EventMapperRoundTripTests
{
    private static readonly DateTimeZone Berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
    private static readonly DateTimeZone Perth = DateTimeZoneProviders.Tzdb["Australia/Perth"];
    private static readonly Instant Now = Instant.FromUtc(2026, 5, 1, 8, 0);

    private static CalendarEvent RoundTrip(CalendarEvent ev)
    {
        var record = EventMapper.ToRecord(ev);
        Assert.True(EventMapper.TryMap(record, out var back, out var rejection), rejection?.Detail);
        return back!;
    }

    [Fact]
    public void TimedEvent_EveryPropertySurvives()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Design review",
                EventTiming.CreateTimed(
                    new LocalDateTime(2026, 6, 1, 9, 30).InZoneStrictly(Perth),
                    new LocalDateTime(2026, 6, 1, 11, 0).InZoneStrictly(Perth)), Now)
            with
        {
            Notes = "Bring the new mocks",
            Location = "Room 4",
            Reminder = new EventReminder(15),
            ColorHex = "#7FA6D6",
            Revision = 7,
            CreatedAt = Now,
            UpdatedAt = Now + Duration.FromMinutes(30)
        };

        var back = RoundTrip(ev);

        Assert.Equal(ev, back);
        Assert.Equal("Australia/Perth", Assert.IsType<EventTiming.Timed>(back.Timing).Start.Zone.Id);
        Assert.Equal(new EventReminder(15), back.Reminder);
        Assert.Equal("#7FA6D6", back.ColorHex);
        Assert.Equal(7, back.Revision);
        Assert.Equal(ev.UpdatedAt, back.UpdatedAt);
    }

    [Fact]
    public void AllDayEvent_KeepsInclusiveEndAndDayCount()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Offsite",
            EventTiming.CreateAllDay(new LocalDate(2026, 3, 30), new LocalDate(2026, 4, 2)), Now);

        var back = RoundTrip(ev);
        var allDay = Assert.IsType<EventTiming.AllDay>(back.Timing);

        Assert.Equal(new LocalDate(2026, 3, 30), allDay.Start);
        Assert.Equal(new LocalDate(2026, 4, 2), allDay.EndInclusive);
        Assert.Equal(4, allDay.DayCount);
    }

    [Fact]
    public void LeapDay_Survives()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Leap",
            EventTiming.CreateAllDay(new LocalDate(2028, 2, 29), new LocalDate(2028, 2, 29)), Now);
        Assert.Equal(new LocalDate(2028, 2, 29), Assert.IsType<EventTiming.AllDay>(RoundTrip(ev).Timing).EndInclusive);
    }

    [Fact]
    public void TimedEventAcrossSpringForwardGap_SurvivesItsZoneAndInstant()
    {
        // 02:30 does not exist in Berlin on 2026-03-29; InZoneLeniently moves it forward to 03:30 CEST.
        var start = new LocalDateTime(2026, 3, 29, 2, 30).InZoneLeniently(Berlin);
        var end = new LocalDateTime(2026, 3, 29, 5, 0).InZoneLeniently(Berlin);
        var ev = CalendarEvent.Create(CalendarId.New(), "Across the gap", EventTiming.CreateTimed(start, end), Now);

        var back = Assert.IsType<EventTiming.Timed>(RoundTrip(ev).Timing);
        Assert.Equal(start.ToInstant(), back.Start.ToInstant());
        Assert.Equal(end.ToInstant(), back.End.ToInstant());
        Assert.Equal("Europe/Berlin", back.Start.Zone.Id);
        // The wall clock really did move forward; the stored instant is what matters.
        Assert.Equal(3, back.Start.Hour);
    }

    [Fact]
    public void TimedEventAcrossAutumnFold_SurvivesAsTheSameInstant()
    {
        // 02:30 occurs twice in Berlin on 2026-10-25; the earlier occurrence is chosen.
        var start = new LocalDateTime(2026, 10, 25, 2, 30).InZoneLeniently(Berlin);
        var end = new LocalDateTime(2026, 10, 25, 4, 0).InZoneLeniently(Berlin);
        var ev = CalendarEvent.Create(CalendarId.New(), "Across the fold", EventTiming.CreateTimed(start, end), Now);

        var back = Assert.IsType<EventTiming.Timed>(RoundTrip(ev).Timing);
        Assert.Equal(start.ToInstant(), back.Start.ToInstant());
        Assert.Equal(Offset.FromHours(2), back.Start.Offset);
    }

    [Fact]
    public void NullableFields_StayNull()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Bare",
            EventTiming.CreateAllDay(new LocalDate(2026, 1, 5), new LocalDate(2026, 1, 5)), Now);

        var back = RoundTrip(ev);
        Assert.Null(back.Notes);
        Assert.Null(back.Location);
        Assert.Null(back.Reminder);
        Assert.Null(back.ColorHex);
        Assert.Null(back.DeletedAt);
        Assert.False(back.IsDeleted);
    }

    [Fact]
    public void SoftDeletedEvent_SurvivesWithItsDeletionStamp()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Gone",
            EventTiming.CreateAllDay(new LocalDate(2026, 1, 5), new LocalDate(2026, 1, 5)), Now)
            .Delete(Now + Duration.FromDays(1));

        var back = RoundTrip(ev);
        Assert.True(back.IsDeleted);
        Assert.Equal(Now + Duration.FromDays(1), back.DeletedAt);
        Assert.Equal(2, back.Revision);
    }

    [Fact]
    public void Colour_IsNormalisedToUpperInvariant()
    {
        var ev = CalendarEvent.Create(CalendarId.New(), "Colour",
            EventTiming.CreateAllDay(new LocalDate(2026, 1, 5), new LocalDate(2026, 1, 5)), Now)
            .Edit(new EventEdit { ColorHex = Change.To<string?>("7fa6d6") }, Now);

        Assert.Equal("#7FA6D6", RoundTrip(ev).ColorHex);
    }
}

/// <summary>Editing rules: a partial edit must not disturb what it did not mention.</summary>
public class EventEditTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 5, 1, 8, 0);

    private static CalendarEvent Sample() => CalendarEvent.Create(CalendarId.New(), "Original",
            EventTiming.CreateAllDay(new LocalDate(2026, 5, 4), new LocalDate(2026, 5, 4)), Now)
        with
    { Notes = "keep me", Location = "Office", Reminder = new EventReminder(30), ColorHex = "#A58BD6" };

    [Fact]
    public void Edit_ChangesOnlyWhatWasMentioned()
    {
        var ev = Sample();
        var edited = ev.Edit(new EventEdit { Title = Change.To("Renamed") }, Now + Duration.FromMinutes(5));

        Assert.Equal("Renamed", edited.Title);
        Assert.Equal("keep me", edited.Notes);
        Assert.Equal("Office", edited.Location);
        Assert.Equal(new EventReminder(30), edited.Reminder);
        Assert.Equal("#A58BD6", edited.ColorHex);
        Assert.Equal(ev.Timing, edited.Timing);
        Assert.Equal(ev.CreatedAt, edited.CreatedAt);
        Assert.Equal(2, edited.Revision);
    }

    [Fact]
    public void Edit_ClearsAFieldWhenAskedTo()
    {
        var edited = Sample().Edit(new EventEdit
        {
            Notes = Change.To<string?>(null),
            Reminder = Change.To<EventReminder?>(null),
            ColorHex = Change.To<string?>(null)
        }, Now);

        Assert.Null(edited.Notes);
        Assert.Null(edited.Reminder);
        Assert.Null(edited.ColorHex);
        Assert.Equal("Office", edited.Location); // not mentioned, so untouched
    }

    [Fact]
    public void Edit_WidensTimingAcrossDays()
    {
        var ev = Sample();
        var wider = ev.Edit(new EventEdit
        {
            Timing = Change.To<EventTiming>(EventTiming.CreateAllDay(new LocalDate(2026, 5, 4), new LocalDate(2026, 5, 7)))
        }, Now);

        Assert.Equal(4, Assert.IsType<EventTiming.AllDay>(wider.Timing).DayCount);
    }

    [Fact]
    public void Edit_RejectsBlankTitleAndBadColour()
    {
        Assert.Throws<ArgumentException>(() => Sample().Edit(new EventEdit { Title = Change.To("   ") }, Now));
        Assert.Throws<ArgumentException>(() => Sample().Edit(new EventEdit { ColorHex = Change.To<string?>("blue") }, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new EventReminder(-1));
    }

    [Fact]
    public void Delete_IsIdempotent()
    {
        var ev = Sample();
        var once = ev.Delete(Now);
        var twice = once.Delete(Now + Duration.FromHours(1));
        Assert.Equal(once.DeletedAt, twice.DeletedAt);
        Assert.Equal(once.Revision, twice.Revision);
    }
}

/// <summary>
/// Rows that cannot be trusted are rejected with a specific reason and are never guessed at.
/// </summary>
public class EventMapperRejectionTests
{
    private static EventRecord Row(
        long? kind = 1, string? startDate = "2026-05-04", string? endDate = "2026-05-04",
        string? tz = null, long? startMs = null, long? endMs = null,
        string? id = null, string? title = "Event", long? reminder = null, string? colour = null)
        => new(
            id ?? Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            title,
            null, null,
            kind,
            startMs, endMs, tz,
            startDate, endDate,
            1L, 0L, 0L,
            null, reminder, colour);

    private static RecordRejection Reject(EventRecord row)
    {
        Assert.False(EventMapper.TryMap(row, out _, out var rejection));
        return Assert.IsType<RecordRejection>(rejection);
    }

    [Fact]
    public void UnknownTimeZone_IsRejectedNotTreatedAsUtc()
    {
        var r = Reject(Row(kind: 0, startDate: null, endDate: null, tz: "Mars/Olympus", startMs: 0L, endMs: 1000L));
        Assert.Equal(RecordRejectionReason.UnknownTimeZone, r.Reason);
        Assert.Contains("Mars/Olympus", r.Detail);
    }

    [Fact]
    public void NonIsoDate_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.InvalidDate, Reject(Row(startDate: "04/05/2026")).Reason);
    }

    [Fact]
    public void ReversedAllDayRange_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.InvalidAllDayRange,
            Reject(Row(startDate: "2026-05-05", endDate: "2026-05-04")).Reason);
    }

    [Fact]
    public void ReversedTimedRange_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.InvalidTimedRange,
            Reject(Row(kind: 0, startDate: null, endDate: null, tz: "UTC", startMs: 5000L, endMs: 5000L)).Reason);
    }

    [Fact]
    public void UnknownTimingKind_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.UnknownTimingKind, Reject(Row(kind: 7)).Reason);
    }

    [Fact]
    public void MissingTimedColumns_AreMissingFields()
    {
        Assert.Equal(RecordRejectionReason.MissingField,
            Reject(Row(kind: 0, startDate: null, endDate: null, tz: "UTC", startMs: null, endMs: 1000L)).Reason);
    }

    [Fact]
    public void MalformedIdentifier_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.MalformedIdentifier, Reject(Row(id: "not-a-guid")).Reason);
        Assert.Equal(RecordRejectionReason.MalformedIdentifier, Reject(Row(id: Guid.Empty.ToString())).Reason);
    }

    [Fact]
    public void InvalidReminder_IsRejectedRatherThanDropped()
    {
        Assert.Equal(RecordRejectionReason.InvalidReminder, Reject(Row(reminder: -5L)).Reason);
        Assert.Equal(RecordRejectionReason.InvalidReminder, Reject(Row(reminder: 999_999L)).Reason);
    }

    [Fact]
    public void InvalidColour_IsRejected()
    {
        Assert.Equal(RecordRejectionReason.InvalidColor, Reject(Row(colour: "purple")).Reason);
    }

    [Fact]
    public void WrongColumnType_IsAnUnreadableRecordWithDetail()
    {
        var bad = Row() with { StartDate = 20260504L };
        var r = Reject(bad);
        Assert.Equal(RecordRejectionReason.UnreadableRecord, r.Reason);
        Assert.Contains("start_date", r.Detail);
    }
}
