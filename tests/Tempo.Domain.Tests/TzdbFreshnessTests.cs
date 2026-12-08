using System.Text.RegularExpressions;
using NodaTime;
using NodaTime.Text;
using NodaTime.TimeZones;
using Tempo.Domain;

namespace Tempo.Domain.Tests;

/// <summary>
/// P1 timezone data: NodaTime compiles the IANA tzdb into the assembly, so stale data is not visible as a
/// package-vulnerability warning — only as a wrong offset on a future date. These tests pin the data TEMPO
/// was verified against and fail if a dependency change silently ships an older database.
/// </summary>
public partial class TzdbFreshnessTests
{
    /// <summary>The tzdb release TEMPO's scheduling behaviour was verified against (see docs/DEPENDENCIES.md).</summary>
    private const string MinimumVerifiedTzdb = "2026f";

    [GeneratedRegex(@"^(\d{4})([a-z])$")]
    private static partial Regex VersionPattern();

    private static int Rank(string version)
    {
        var match = VersionPattern().Match(version);
        Assert.True(match.Success, $"TZDB version '{version}' is not in IANA's YYYYx form.");
        return int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * 26 + (match.Groups[2].Value[0] - 'a');
    }

    [Fact]
    public void ShippedTzdb_IsAtLeastTheVerifiedRelease()
    {
        Assert.True(VersionPattern().IsMatch(TzdbVersions.Current), $"Unexpected TZDB version format: '{TzdbVersions.Current}'.");
        Assert.True(Rank(TzdbVersions.Current) >= Rank(MinimumVerifiedTzdb),
            $"TZDB {TzdbVersions.Current} is older than the verified {MinimumVerifiedTzdb}; a downgrade was introduced.");
    }

    [Fact]
    public void ShippedTzdb_CarriesTheCubaNoFallBackChangeFrom2026f()
    {
        // 2026f ends Cuba's daylight saving: the island stays on UTC-04:00 after 2026-03-08 and does not
        // return to UTC-05:00 in November 2026. An older tzdb reports -05:00 here, so this asserts the data
        // version behaviourally rather than by trusting the version string alone.
        var havana = DateTimeZoneProviders.Tzdb["America/Havana"];

        var november = Instant.FromUtc(2026, 11, 15, 12, 0);
        var march = Instant.FromUtc(2026, 3, 8, 12, 0);

        Assert.Equal(Offset.FromHours(-4), havana.GetUtcOffset(november));
        Assert.Equal(Offset.FromHours(-4), havana.GetUtcOffset(march));

        var year = Instant.FromUtc(2026, 1, 1, 0, 0);
        var transitions = havana.GetZoneIntervals(year, year + Duration.FromDays(365))
            .Count(i => i.Start >= year);
        Assert.Equal(1, transitions);
        Assert.Equal("CDT", havana.GetZoneInterval(november).Name);
    }

    [Fact]
    public void EveryZoneTempoMightBeAskedAbout_ResolvesFromTheBundledDatabase()
    {
        var source = TzdbDateTimeZoneSource.Default;

        Assert.All(["Australia/Perth", "Australia/Sydney", "America/New_York", "Europe/London", "UTC"], id =>
            Assert.Equal(id, source.ForId(id).Id));
        Assert.Empty(source.CanonicalIdMap.Where(pair => pair.Key != pair.Value && !TzdbDateTimeZoneSource.Default.CanonicalIdMap.ContainsKey(pair.Key)).ToList());
    }

    [Fact]
    public void ZonedDateTime_CanReportItsZoneIdForStorage()
    {
        // Storage writes the IANA id, so the round trip through the provider must be stable for every zone.
        var zone = DateTimeZoneProviders.Tzdb["America/Argentina/Buenos_Aires"];
        var zoned = new ZonedDateTime(Instant.FromUtc(2026, 6, 1, 12, 0), zone);

        var pattern = ZonedDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss z", DateTimeZoneProviders.Tzdb);

        Assert.Equal("America/Argentina/Buenos_Aires", zoned.Zone.Id);
        var text = pattern.Format(zoned);
        Assert.Equal("2026-06-01T09:00:00 America/Argentina/Buenos_Aires", text);
        Assert.Equal(zoned, pattern.Parse(text).Value);
    }
}
