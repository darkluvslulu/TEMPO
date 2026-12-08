namespace Tempo.DependencyAudit;

/// <summary>
/// Decides whether a dependency audit succeeded. Every path that is not "the command ran, exited zero, and its
/// JSON was understood" ends in <see cref="AuditOutcome.CannotVerify"/>; no path ends in
/// <see cref="AuditOutcome.Clean"/> by default.
/// </summary>
public static class DependencyAuditor
{
    public static async Task<AuditResult> RunAsync(
        IDotnetListRunner runner,
        string target,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        var command = await runner.ListVulnerablePackagesAsync(target, timeout, cancellationToken).ConfigureAwait(false);

        if (command.TimedOut)
        {
            return AuditResult.CannotVerify(
                $"The dependency audit did not finish within {timeout.TotalSeconds:0} seconds; the result is unknown.",
                command.ExitCode);
        }

        if (command.ExitCode != 0)
        {
            var diagnostics = new List<string>
            {
                $"'dotnet list package --vulnerable' exited with code {command.ExitCode}; the audit did not complete.",
            };

            foreach (var line in FirstMeaningfulLines(command.StandardError, command.StandardOutput))
            {
                diagnostics.Add(line);
            }

            if (diagnostics.Count == 1)
            {
                diagnostics.Add("The command produced no diagnostic output.");
            }

            return AuditResult.CannotVerify(diagnostics[0], command.ExitCode, diagnostics.Skip(1).ToList());
        }

        if (string.IsNullOrWhiteSpace(command.StandardOutput))
        {
            return AuditResult.CannotVerify(
                "'dotnet list package --vulnerable' exited successfully but produced no output; nothing was audited.",
                command.ExitCode);
        }

        var parsed = PackageListParser.Parse(command.StandardOutput);
        if (parsed.Error is not null)
        {
            var diagnostics = new List<string> { parsed.Error };
            diagnostics.AddRange(FirstMeaningfulLines(command.StandardError, command.StandardOutput));
            return AuditResult.CannotVerify(parsed.Error, command.ExitCode, diagnostics.Skip(1).ToList());
        }

        return parsed.Findings.Count == 0
            ? new AuditResult(AuditOutcome.Clean, [], [], command.ExitCode)
            : new AuditResult(AuditOutcome.Vulnerable, parsed.Findings, [], command.ExitCode);
    }

    /// <summary>Keeps the report short but never discards the reason: stderr first, then stdout, capped.</summary>
    private static IEnumerable<string> FirstMeaningfulLines(string standardError, string standardOutput)
    {
        foreach (var source in new[] { standardError, standardOutput })
        {
            foreach (var raw in source.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('{'))
                {
                    continue;
                }

                yield return line.Length > 400 ? line[..400] + "…" : line;
            }
        }
    }
}
