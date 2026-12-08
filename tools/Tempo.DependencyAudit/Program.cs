using System.Globalization;
using Tempo.DependencyAudit;

var target = "Tempo.slnx";
string? jsonPath = null;
var timeoutSeconds = 300;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--target" when i + 1 < args.Length:
            target = args[++i];
            break;
        case "--json" when i + 1 < args.Length:
            jsonPath = args[++i];
            break;
        case "--timeout-seconds" when i + 1 < args.Length:
            if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutSeconds) || timeoutSeconds <= 0)
            {
                Console.Error.WriteLine("--timeout-seconds must be a positive integer.");
                return 2;
            }

            break;
        case "--help" or "-h":
            Console.WriteLine("""
                Usage: dotnet run --project tools/Tempo.DependencyAudit -- [options]

                  --target <path>          Solution or project to audit (default: Tempo.slnx)
                  --json <path>            Also write a machine-readable report
                  --timeout-seconds <n>    Fail if the audit does not finish in time (default: 300)

                Exit codes: 0 audited and clean, 1 audited and vulnerable, 2 could not verify.
                """);
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument: {args[i]}");
            return 2;
    }
}

var result = await DependencyAuditor.RunAsync(
    new DotnetListRunner(),
    target,
    TimeSpan.FromSeconds(timeoutSeconds),
    CancellationToken.None);

Console.Write(AuditReport.ToText(result, target));

if (jsonPath is not null)
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(jsonPath));
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    await File.WriteAllTextAsync(jsonPath, AuditReport.ToJson(result, target, DateTimeOffset.UtcNow));
    Console.WriteLine($"  Report written to {jsonPath}");
}

return AuditReport.ExitCodeFor(result.Outcome);
