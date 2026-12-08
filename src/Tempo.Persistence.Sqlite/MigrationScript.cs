using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Tempo.Persistence.Sqlite;

/// <summary>
/// One embedded migration: its version, its SQL, and the checksum recorded in the database when it is applied.
/// </summary>
/// <param name="Version">Ordering key and file name, e.g. <c>0002_event_detail_and_soft_delete</c>.</param>
/// <param name="Sql">The script as embedded in the assembly.</param>
/// <param name="Checksum">Lower-case hex SHA-256 of the normalised script.</param>
public sealed partial record MigrationScript(string Version, string Sql, string Checksum)
{
    /// <summary>
    /// Hashes a migration so an edited historical migration is detectable.
    /// <para>
    /// Line endings are normalised (CRLF and lone CR become LF) and a leading byte-order mark is dropped
    /// before hashing. Without that, the same file checked out on Windows and on Linux would produce
    /// different checksums and a shared database would look corrupt to whoever opened it second. Nothing
    /// else is normalised: whitespace, comments and statement order are all part of the migration's identity.
    /// </para>
    /// </summary>
    public static string ComputeChecksum(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var normalised = sql.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalised.StartsWith('\uFEFF')) normalised = normalised[1..];
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalised));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Version ordering by numeric prefix, exposed for LINQ so every call site sorts identically.</summary>
    public static IComparer<string> VersionComparer { get; } = Comparer<string>.Create(CompareVersions);

    /// <summary>Compares versions using the numeric prefix so 0002 sorts before 0010.</summary>
    public static int CompareVersions(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var l = Prefix().Match(left);
        var r = Prefix().Match(right);
        if (l.Success && r.Success &&
            long.TryParse(l.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ln) &&
            long.TryParse(r.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rn) &&
            ln != rn)
        {
            return ln.CompareTo(rn);
        }

        return string.CompareOrdinal(left, right);
    }

    [GeneratedRegex("^[0-9]+")]
    private static partial Regex Prefix();
}
