namespace Tempo.Application;

/// <summary>Why a stored record could not be turned into a domain object.</summary>
public enum RecordRejectionReason
{
    /// <summary>The row's time zone id is not present in the bundled IANA database.</summary>
    UnknownTimeZone,

    /// <summary>A stored date is not an ISO yyyy-MM-dd value.</summary>
    InvalidDate,

    /// <summary>An all-day event ends before it starts.</summary>
    InvalidAllDayRange,

    /// <summary>A timed event ends at or before its start.</summary>
    InvalidTimedRange,

    /// <summary><c>timing_kind</c> is neither 0 (timed) nor 1 (all-day).</summary>
    UnknownTimingKind,

    /// <summary>A column required for this row's timing kind is NULL.</summary>
    MissingField,

    /// <summary>A stored identifier is not a GUID.</summary>
    MalformedIdentifier,

    /// <summary>A stored reminder is negative or further ahead than the model allows.</summary>
    InvalidReminder,

    /// <summary>A stored colour override is not a #RRGGBB value.</summary>
    InvalidColor,

    /// <summary>The row could not be read at all; see <see cref="RecordRejection.Detail"/>.</summary>
    UnreadableRecord
}

/// <summary>
/// A record that was read from the database but rejected instead of being mapped.
/// Rejections are diagnostics only: the row is never modified, deleted or rewritten.
/// </summary>
/// <param name="Table">Table the row came from (<c>events</c> or <c>calendars</c>).</param>
/// <param name="RecordId">Primary key as stored, or <c>(unreadable)</c> when the key itself cannot be read.</param>
/// <param name="Reason">Machine-readable cause.</param>
/// <param name="Detail">Human-readable explanation, including the offending value where one exists.</param>
public sealed record RecordRejection(string Table, string RecordId, RecordRejectionReason Reason, string Detail);

/// <summary>
/// The outcome of a read: every record that could be mapped, plus every record that could not.
/// A non-empty <see cref="Rejected"/> list means the result is <em>incomplete</em> and callers must say so.
/// </summary>
public sealed record QueryResult<T>(IReadOnlyList<T> Items, IReadOnlyList<RecordRejection> Rejected)
    where T : class
{
    /// <summary>True when every row in range was read successfully.</summary>
    public bool IsComplete => Rejected.Count == 0;
}

/// <summary>Result of a full-table diagnostic scan; nothing is materialised beyond the rejections.</summary>
public sealed record DatabaseScanReport(int TotalRows, int ValidRows, IReadOnlyList<RecordRejection> Rejected)
{
    public bool IsComplete => Rejected.Count == 0;
}
