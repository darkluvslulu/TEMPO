using System.Xml.Linq;

namespace Tempo.Architecture.Tests;

/// <summary>
/// Reads the projects out of <c>Tempo.slnx</c> instead of a hand-maintained list, so a project that exists but
/// has no architecture rule is discovered rather than ignored. The solution is the build's own source of truth:
/// a project missing from it is not built, and a project in it is built on every machine.
/// </summary>
public static class SolutionProjects
{
    public sealed record Entry(string Path, string Name, string Folder);

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Tempo.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Tempo.slnx not found above the test output directory.");
    }

    /// <summary>Every project in the solution, with the solution folder it belongs to (src, tests, tools, benchmarks).</summary>
    public static IReadOnlyList<Entry> All(string? root = null)
    {
        root ??= RepoRoot();
        var solution = XDocument.Load(System.IO.Path.Combine(root, "Tempo.slnx"));

        var entries = new List<Entry>();
        foreach (var folder in solution.Descendants("Folder"))
        {
            var folderName = ((string?)folder.Attribute("Name"))?.Trim('/') ?? "";
            foreach (var project in folder.Elements("Project"))
            {
                var path = (string?)project.Attribute("Path");
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new InvalidOperationException($"A Project entry in solution folder '{folderName}' has no Path.");
                }

                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                entries.Add(new Entry(path, name, folderName));
            }
        }

        if (entries.Count == 0)
        {
            throw new InvalidOperationException("Tempo.slnx listed no projects; the discovery itself is broken.");
        }

        return entries;
    }

    /// <summary>The projects the dependency rules apply to: everything under <c>src/</c>.</summary>
    public static IReadOnlyList<Entry> Shipped(string? root = null) =>
        All(root).Where(e => e.Folder == "src").ToList();

    /// <summary>Project names referenced by a project file, read from its <c>ProjectReference</c> items.</summary>
    public static IReadOnlyList<string> ReferencesOf(string root, string relativePath)
    {
        var full = System.IO.Path.Combine(root, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"Project file listed in Tempo.slnx does not exist: {relativePath}", full);
        }

        return XDocument.Load(full).Descendants("ProjectReference")
            .Select(e => (string?)e.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => System.IO.Path.GetFileNameWithoutExtension(include!.Replace('\\', '/')))
            .ToList();
    }
}
