using NodaTime.TimeZones;

namespace Tempo.Domain;

/// <summary>
/// The IANA time zone database version compiled into the running application.
/// Diagnostics quote this version so a rejected zone id can be judged against the data actually shipped.
/// </summary>
public static class TzdbVersions
{
    /// <summary>For example <c>2026f</c>.</summary>
    public static string Current { get; } = TzdbDateTimeZoneSource.Default.TzdbVersion;
}
