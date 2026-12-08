namespace Tempo.Persistence.Sqlite;

/// <summary>
/// One <c>events</c> row exactly as storage holds it: untyped values, nullable everywhere, in column order.
/// <para>
/// This type is the only thing <see cref="EventMapper"/> reads, so mapping can be tested against realistic
/// malformed data without a database, and the repository cannot quietly grow a second interpretation of
/// the schema.
/// </para>
/// </summary>
public sealed record EventRecord(
    object? Id,
    object? CalendarId,
    object? Title,
    object? Notes,
    object? Location,
    object? TimingKind,
    object? StartUtcMs,
    object? EndUtcMs,
    object? TimeZoneId,
    object? StartDate,
    object? EndDate,
    object? Revision,
    object? CreatedMs,
    object? UpdatedMs,
    object? DeletedMs,
    object? ReminderMinutes,
    object? ColorHex);

/// <summary>Column names, in the order <see cref="EventRecord"/> expects, for building SELECT and INSERT.</summary>
public static class EventColumns
{
    public static readonly IReadOnlyList<string> Names =
    [
        "id", "calendar_id", "title", "notes", "location", "timing_kind",
        "start_utc_ms", "end_utc_ms", "tz_id", "start_date", "end_date",
        "revision", "created_ms", "updated_ms", "deleted_ms", "reminder_minutes", "color_hex"
    ];

    public static string SelectList => string.Join(", ", Names);
}
