using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Tempo.DependencyAudit;

/// <summary>Renders an <see cref="AuditResult"/> for a human and for a machine, without changing its outcome.</summary>
public static class AuditReport
{
    /// <summary>Exit code 0: audited, no vulnerabilities. 1: audited, vulnerabilities found. 2: could not verify.</summary>
    public static int ExitCodeFor(AuditOutcome outcome) => outcome switch
    {
        AuditOutcome.Clean => 0,
        AuditOutcome.Vulnerable => 1,
        _ => 2,
    };

    public static string ToJson(AuditResult result, string target, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("outcome", result.Outcome.ToString());
            writer.WriteString("target", target);
            writer.WriteString("generatedAt", generatedAt.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteNumber("commandExitCode", result.CommandExitCode);
            writer.WriteBoolean("verified", result.Outcome != AuditOutcome.CannotVerify);

            writer.WriteStartArray("findings");
            foreach (var finding in result.Findings)
            {
                writer.WriteStartObject();
                writer.WriteString("project", finding.Project);
                writer.WriteString("framework", finding.Framework);
                writer.WriteString("package", finding.PackageId);
                writer.WriteString("resolvedVersion", finding.ResolvedVersion);
                writer.WriteString("severity", finding.Severity);
                writer.WriteString("advisoryUrl", finding.AdvisoryUrl);
                writer.WriteBoolean("transitive", finding.Transitive);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("diagnostics");
            foreach (var diagnostic in result.Diagnostics)
            {
                writer.WriteStringValue(diagnostic);
            }

            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string ToText(AuditResult result, string target)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Dependency audit of {target}");

        switch (result.Outcome)
        {
            case AuditOutcome.Clean:
                text.AppendLine("  Result: clean — no known vulnerable packages, direct or transitive.");
                break;

            case AuditOutcome.Vulnerable:
                text.AppendLine(CultureInfo.InvariantCulture, $"  Result: FAILED — {result.Findings.Count} vulnerable package reference(s).");
                foreach (var finding in result.Findings)
                {
                    var scope = finding.Transitive ? "transitive" : "direct";
                    text.AppendLine(CultureInfo.InvariantCulture,
                        $"    {finding.Severity}: {finding.PackageId} {finding.ResolvedVersion} ({scope}) in {finding.Project} [{finding.Framework}]");
                    if (!string.IsNullOrWhiteSpace(finding.AdvisoryUrl))
                    {
                        text.AppendLine(CultureInfo.InvariantCulture, $"      {finding.AdvisoryUrl}");
                    }
                }

                text.AppendLine("  Do not suppress: upgrade, override or remove the package. Record the decision in docs/DEPENDENCIES.md.");
                break;

            default:
                text.AppendLine("  Result: COULD NOT VERIFY — the dependency graph is unknown, which is treated as a failure.");
                foreach (var diagnostic in result.Diagnostics)
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"    {diagnostic}");
                }

                break;
        }

        return text.ToString();
    }
}
