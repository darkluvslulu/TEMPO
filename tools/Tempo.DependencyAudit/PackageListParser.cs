using System.Text.Json;

namespace Tempo.DependencyAudit;

/// <summary>
/// Parses the JSON emitted by <c>dotnet list &lt;target&gt; package --vulnerable --include-transitive --format json</c>.
/// <para>
/// The parser is deliberately strict about structure and lenient about wording: any shape it does not
/// recognise is a failure to verify rather than a clean result, because an audit that reports "clean" when it
/// did not understand the output is worse than no audit at all.
/// </para>
/// </summary>
public static class PackageListParser
{
    /// <summary>A successful parse: either findings (possibly empty) or a reason the output could not be trusted.</summary>
    public sealed record ParseResult(IReadOnlyList<VulnerabilityFinding> Findings, string? Error);

    public static ParseResult Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return new ParseResult([], $"Command output was not valid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ParseResult([], $"Expected a JSON object at the root, found {root.ValueKind}.");
            }

            if (!root.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
            {
                return new ParseResult([], "JSON contains no 'projects' array, so no project was actually audited.");
            }

            if (projects.GetArrayLength() == 0)
            {
                return new ParseResult([], "'projects' is empty, so no project was actually audited.");
            }

            var findings = new List<VulnerabilityFinding>();
            var projectCount = 0;

            foreach (var project in projects.EnumerateArray())
            {
                var path = RequireString(project, "path");
                if (path is null)
                {
                    return new ParseResult([], "A project entry has no 'path'.");
                }

                projectCount++;
                var error = ReadProject(project, path, findings);
                if (error is not null)
                {
                    return new ParseResult([], error);
                }
            }

            if (projectCount == 0)
            {
                return new ParseResult([], "No project entries were present in the audit output.");
            }

            return new ParseResult(findings, null);
        }
    }

    private static string? ReadProject(JsonElement project, string path, List<VulnerabilityFinding> findings)
    {
        var unrecognised = UnknownVulnerabilityProperties(project);
        if (unrecognised is not null)
        {
            return $"Project '{path}' contains an unrecognised vulnerability-shaped property '{unrecognised}'; the audit cannot interpret it.";
        }

        if (!project.TryGetProperty("frameworks", out var frameworks))
        {
            // A project with no frameworks has no packages to audit; that is legitimately empty, not unknown.
            return null;
        }

        if (frameworks.ValueKind != JsonValueKind.Array)
        {
            return $"Project '{path}' has a non-array 'frameworks' property.";
        }

        foreach (var framework in frameworks.EnumerateArray())
        {
            var name = RequireString(framework, "framework") ?? "(unknown framework)";
            var badFrameworkProperty = UnknownVulnerabilityProperties(framework);
            if (badFrameworkProperty is not null)
            {
                return $"Project '{path}' framework '{name}' contains an unrecognised property '{badFrameworkProperty}'.";
            }

            var error = ReadPackages(framework, "topLevelPackages", path, name, transitive: false, findings)
                        ?? ReadPackages(framework, "transitivePackages", path, name, transitive: true, findings);
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ReadPackages(
        JsonElement framework,
        string property,
        string project,
        string frameworkName,
        bool transitive,
        List<VulnerabilityFinding> findings)
    {
        if (!framework.TryGetProperty(property, out var packages) || packages.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (packages.ValueKind != JsonValueKind.Array)
        {
            return $"Project '{project}' framework '{frameworkName}' has a non-array '{property}' property.";
        }

        foreach (var package in packages.EnumerateArray())
        {
            var id = RequireString(package, "id");
            if (id is null)
            {
                return $"Project '{project}' framework '{frameworkName}' has a package entry with no 'id'.";
            }

            var badPackageProperty = UnknownVulnerabilityProperties(package);
            if (badPackageProperty is not null)
            {
                return $"Package '{id}' in '{project}' has an unrecognised vulnerability-shaped property '{badPackageProperty}'.";
            }

            if (!package.TryGetProperty("vulnerabilities", out var vulnerabilities))
            {
                continue;
            }

            if (vulnerabilities.ValueKind != JsonValueKind.Array)
            {
                return $"Package '{id}' in '{project}' has a non-array 'vulnerabilities' property.";
            }

            var resolved = RequireString(package, "resolvedVersion");
            foreach (var vulnerability in vulnerabilities.EnumerateArray())
            {
                var severity = RequireString(vulnerability, "severity");
                if (severity is null)
                {
                    return $"Vulnerability entry for '{id}' in '{project}' has no 'severity'.";
                }

                findings.Add(new VulnerabilityFinding(
                    project,
                    frameworkName,
                    id,
                    resolved,
                    severity,
                    RequireString(vulnerability, "advisoryurl"),
                    transitive));
            }
        }

        return null;
    }

    private static string? RequireString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// Guards against a future NuGet schema that renames the vulnerabilities array: if a property looks like it
    /// is about vulnerabilities and is not the one we read, the output is not safe to call clean.
    /// </summary>
    private static string? UnknownVulnerabilityProperties(JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            var name = property.Name;
            if (name.Contains("vulnerab", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(name, "vulnerabilities", StringComparison.Ordinal) &&
                !string.Equals(name, "vulnerable", StringComparison.Ordinal))
            {
                return name;
            }
        }

        return null;
    }
}
