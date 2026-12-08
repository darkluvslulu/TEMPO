using System.Diagnostics;

namespace Tempo.DependencyAudit;

/// <summary>The raw result of invoking the CLI: nothing is interpreted here, so failures stay distinguishable.</summary>
public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut)
{
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

public interface IDotnetListRunner
{
    Task<CommandResult> ListVulnerablePackagesAsync(string target, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// Runs <c>dotnet list &lt;target&gt; package --vulnerable --include-transitive --format json</c>.
/// Output is captured in full and never streamed to a terminal, so the machine-readable payload cannot be
/// interleaved with progress text.
/// </summary>
public sealed class DotnetListRunner : IDotnetListRunner
{
    private readonly string _dotnetPath;

    public DotnetListRunner(string? dotnetPath = null) => _dotnetPath = dotnetPath ?? "dotnet";

    public async Task<CommandResult> ListVulnerablePackagesAsync(string target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(_dotnetPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in new[] { "list", target, "package", "--vulnerable", "--include-transitive", "--format", "json" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Deterministic culture: severity names and numbers must not depend on the machine's locale.
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return new CommandResult(-1, "", "The dotnet process could not be started.", TimedOut: false);
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new CommandResult(-1, "", $"The dotnet process could not be started: {ex.Message}", TimedOut: false);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            return new CommandResult(-1, await SafeResult(stdout), await SafeResult(stderr), TimedOut: true);
        }

        return new CommandResult(process.ExitCode, await SafeResult(stdout), await SafeResult(stderr), TimedOut: false);
    }

    private static async Task<string> SafeResult(Task<string> pending)
    {
        try
        {
            return await pending.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Best effort: the timeout is already the reported failure.
        }
    }
}
