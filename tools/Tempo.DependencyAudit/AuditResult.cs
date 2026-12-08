namespace Tempo.DependencyAudit;

/// <summary>
/// The three states a dependency audit can end in. <see cref="CannotVerify"/> exists so that a broken feed,
/// a missing SDK or unparseable output can never be mistaken for "no vulnerabilities found".
/// </summary>
public enum AuditOutcome
{
    /// <summary>The audit ran and reported no vulnerable packages.</summary>
    Clean,

    /// <summary>The audit ran and reported at least one vulnerable package.</summary>
    Vulnerable,

    /// <summary>The audit could not be completed, so nothing is known about the dependency graph.</summary>
    CannotVerify,
}

/// <summary>One vulnerable package, flattened so the report can be read without the NuGet JSON shape.</summary>
public sealed record VulnerabilityFinding(
    string Project,
    string Framework,
    string PackageId,
    string? ResolvedVersion,
    string Severity,
    string? AdvisoryUrl,
    bool Transitive);

/// <summary>The result of one audit run, including the diagnostics needed to explain a <see cref="AuditOutcome"/>.</summary>
public sealed record AuditResult(
    AuditOutcome Outcome,
    IReadOnlyList<VulnerabilityFinding> Findings,
    IReadOnlyList<string> Diagnostics,
    int CommandExitCode)
{
    public static AuditResult CannotVerify(string reason, int exitCode = -1, IReadOnlyList<string>? extra = null) =>
        new(AuditOutcome.CannotVerify, [], [reason, .. extra ?? []], exitCode);
}
