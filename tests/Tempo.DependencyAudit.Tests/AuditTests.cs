using Tempo.DependencyAudit;

namespace Tempo.DependencyAudit.Tests;

/// <summary>
/// P1 security: the dependency gate must fail when it cannot see the dependency graph, not only when the graph
/// contains a vulnerability. These tests cover every way the command can go wrong, because each one used to
/// produce a green CI run.
/// </summary>
public class AuditTests
{
    private const string CleanJson = """
        {
          "version": 1,
          "parameters": "--vulnerable --include-transitive",
          "sources": ["https://api.nuget.org/v3/index.json"],
          "projects": [ { "path": "/repo/src/Tempo.Domain/Tempo.Domain.csproj" } ]
        }
        """;

    private const string VulnerableJson = """
        {
          "version": 1,
          "parameters": "--vulnerable --include-transitive",
          "projects": [
            {
              "path": "/repo/src/Tempo.Persistence.Sqlite/Tempo.Persistence.Sqlite.csproj",
              "frameworks": [
                {
                  "framework": "net10.0",
                  "topLevelPackages": [
                    {
                      "id": "Example.Direct",
                      "requestedVersion": "1.0.0",
                      "resolvedVersion": "1.0.0",
                      "vulnerabilities": [
                        { "severity": "High", "advisoryurl": "https://github.com/advisories/GHSA-aaaa-bbbb-cccc" }
                      ]
                    }
                  ],
                  "transitivePackages": [
                    {
                      "id": "Example.Transitive",
                      "resolvedVersion": "2.1.0",
                      "vulnerabilities": [
                        { "severity": "Moderate", "advisoryurl": "https://github.com/advisories/GHSA-dddd-eeee-ffff" }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

    private sealed class FakeRunner(CommandResult result) : IDotnetListRunner
    {
        public string? Target { get; private set; }

        public TimeSpan? Timeout { get; private set; }

        public Task<CommandResult> ListVulnerablePackagesAsync(string target, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Target = target;
            Timeout = timeout;
            return Task.FromResult(result);
        }
    }

    private static Task<AuditResult> Run(CommandResult command) =>
        DependencyAuditor.RunAsync(new FakeRunner(command), "Tempo.slnx", TimeSpan.FromSeconds(30));

    [Fact]
    public async Task NoVulnerabilities_IsClean()
    {
        var result = await Run(new CommandResult(0, CleanJson, "", TimedOut: false));

        Assert.Equal(AuditOutcome.Clean, result.Outcome);
        Assert.Empty(result.Findings);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, AuditReport.ExitCodeFor(result.Outcome));
    }

    [Fact]
    public async Task KnownVulnerability_FailsAndIdentifiesPackageScopeAndAdvisory()
    {
        var result = await Run(new CommandResult(0, VulnerableJson, "", TimedOut: false));

        Assert.Equal(AuditOutcome.Vulnerable, result.Outcome);
        Assert.Equal(1, AuditReport.ExitCodeFor(result.Outcome));
        Assert.Equal(2, result.Findings.Count);

        var direct = Assert.Single(result.Findings, f => !f.Transitive);
        Assert.Equal("Example.Direct", direct.PackageId);
        Assert.Equal("High", direct.Severity);
        Assert.Equal("net10.0", direct.Framework);
        Assert.Equal("/repo/src/Tempo.Persistence.Sqlite/Tempo.Persistence.Sqlite.csproj", direct.Project);
        Assert.Equal("https://github.com/advisories/GHSA-aaaa-bbbb-cccc", direct.AdvisoryUrl);

        var transitive = Assert.Single(result.Findings, f => f.Transitive);
        Assert.Equal("Example.Transitive", transitive.PackageId);
        Assert.Equal("2.1.0", transitive.ResolvedVersion);
    }

    [Fact]
    public async Task FeedUnreachable_IsNotClean()
    {
        var result = await Run(new CommandResult(
            1,
            "",
            "error: Unable to load the service index for source https://api.nuget.org/v3/index.json.",
            TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Equal(2, AuditReport.ExitCodeFor(result.Outcome));
        Assert.Contains(result.Diagnostics, d => d.Contains("service index", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Contains("exited with code 1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CommandFailure_IsNotClean()
    {
        var result = await Run(new CommandResult(-1, "", "The dotnet process could not be started: No such file or directory", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("could not be started", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyOutput_SuccessExit_IsNotClean()
    {
        var result = await Run(new CommandResult(0, "   \n", "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("no output", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyProjectsArray_IsNotClean()
    {
        var result = await Run(new CommandResult(0, """{ "version": 1, "projects": [] }""", "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("no project was actually audited", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyJsonObject_IsNotClean()
    {
        var result = await Run(new CommandResult(0, "{}", "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("'projects'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HumanReadableOutputInsteadOfJson_IsNotClean()
    {
        var result = await Run(new CommandResult(0, "The following sources were used:\n  nuget.org\n", "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("not valid JSON", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyVulnerabilitiesArray_IsClean()
    {
        const string json = """
            {
              "projects": [
                {
                  "path": "/repo/p.csproj",
                  "frameworks": [
                    {
                      "framework": "net10.0",
                      "topLevelPackages": [ { "id": "Pkg", "resolvedVersion": "1.0.0", "vulnerabilities": [] } ]
                    }
                  ]
                }
              ]
            }
            """;

        var result = await Run(new CommandResult(0, json, "", TimedOut: false));

        Assert.Equal(AuditOutcome.Clean, result.Outcome);
    }

    [Fact]
    public async Task RenamedVulnerabilitiesProperty_IsNotTreatedAsClean()
    {
        var json = VulnerableJson.Replace("\"vulnerabilities\"", "\"knownVulnerabilities\"", StringComparison.Ordinal);

        var result = await Run(new CommandResult(0, json, "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("knownVulnerabilities", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VulnerabilityWithoutSeverity_IsNotTreatedAsClean()
    {
        var json = VulnerableJson.Replace("""{ "severity": "High", "advisoryurl": "https://github.com/advisories/GHSA-aaaa-bbbb-cccc" }""",
            """{ "advisoryurl": "https://github.com/advisories/GHSA-aaaa-bbbb-cccc" }""", StringComparison.Ordinal);

        var result = await Run(new CommandResult(0, json, "", TimedOut: false));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("no 'severity'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Timeout_IsNotClean()
    {
        var result = await Run(new CommandResult(-1, "", "", TimedOut: true));

        Assert.Equal(AuditOutcome.CannotVerify, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Contains("did not finish", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuditPassesTheTargetAndTimeoutToTheCommand()
    {
        var runner = new FakeRunner(new CommandResult(0, CleanJson, "", TimedOut: false));

        await DependencyAuditor.RunAsync(runner, "src/Tempo.Domain/Tempo.Domain.csproj", TimeSpan.FromSeconds(42));

        Assert.Equal("src/Tempo.Domain/Tempo.Domain.csproj", runner.Target);
        Assert.Equal(TimeSpan.FromSeconds(42), runner.Timeout);
    }

    [Fact]
    public void TextReport_NeverCallsAnUnverifiedAuditClean()
    {
        var result = AuditResult.CannotVerify("The feed was unreachable.");

        var text = AuditReport.ToText(result, "Tempo.slnx");

        Assert.Contains("COULD NOT VERIFY", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Result: clean", text, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonReport_RecordsTheOutcomeAndWhetherItWasVerified()
    {
        var result = new AuditResult(AuditOutcome.CannotVerify, [], ["The feed was unreachable."], 1);

        var json = AuditReport.ToJson(result, "Tempo.slnx", DateTimeOffset.UnixEpoch);

        Assert.Contains("\"outcome\": \"CannotVerify\"", json, StringComparison.Ordinal);
        Assert.Contains("\"verified\": false", json, StringComparison.Ordinal);
        Assert.Contains("The feed was unreachable.", json, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonReport_IsParseableAndListsFindings()
    {
        var findings = new[] { new VulnerabilityFinding("p.csproj", "net10.0", "Pkg", "1.0.0", "High", "https://example.test/adv", true) };
        var result = new AuditResult(AuditOutcome.Vulnerable, findings, [], 0);

        var json = AuditReport.ToJson(result, "Tempo.slnx", DateTimeOffset.UnixEpoch);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var finding = document.RootElement.GetProperty("findings")[0];

        Assert.Equal("Pkg", finding.GetProperty("package").GetString());
        Assert.True(finding.GetProperty("transitive").GetBoolean());
        Assert.Equal("Vulnerable", document.RootElement.GetProperty("outcome").GetString());
    }
}
