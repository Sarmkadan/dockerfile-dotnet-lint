using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Dotnet;

/// <summary>
/// What the linter knows about the .NET application being containerised.
/// </summary>
public sealed class DotnetContext
{
    /// <summary>An empty context, used when no project file could be found.</summary>
    public static readonly DotnetContext Empty = new([]);

    /// <summary>Creates a context from already loaded projects.</summary>
    public DotnetContext(IReadOnlyList<ProjectInfo> projects)
    {
        Projects = projects;
    }

    /// <summary>Gets the projects that were read.</summary>
    public IReadOnlyList<ProjectInfo> Projects { get; }

    /// <summary>Gets the primary project (the first one given or discovered).</summary>
    public ProjectInfo? Primary => Projects.Count > 0 ? Projects[0] : null;

    /// <summary>Gets the inferred .NET version, if known.</summary>
    public Version? DotnetVersion => Primary?.DotnetVersion;

    /// <summary>Gets a value indicating whether the app is published self-contained (or native AOT).</summary>
    public bool SelfContained => Primary?.SelfContained ?? false;

    /// <summary>Loads explicitly named project files.</summary>
    public static DotnetContext FromProjects(IEnumerable<string> paths) =>
        new(paths.Select(ProjectInfo.Load).ToList());

    /// <summary>
    /// Discovers project files referenced by COPY/ADD sources in the Dockerfile, resolved relative
    /// to the build context directory. Missing files are ignored.
    /// </summary>
    public static DotnetContext Discover(Dockerfile dockerfile, string contextDirectory)
    {
        ArgumentNullException.ThrowIfNull(dockerfile);
        var found = new List<string>();
        foreach (var instruction in dockerfile.Instructions.Where(i => i.Keyword is "COPY" or "ADD"))
        {
            if (instruction.GetFlag("from") is not null)
            {
                continue;
            }

            var tokens = instruction.PositionalTokens;
            foreach (var source in tokens.Take(Math.Max(0, tokens.Count - 1)))
            {
                if (!source.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || source.Contains('*', StringComparison.Ordinal))
                {
                    continue;
                }

                var full = Path.GetFullPath(Path.Combine(contextDirectory, source));
                if (File.Exists(full) && !found.Contains(full, StringComparer.Ordinal))
                {
                    found.Add(full);
                }
            }
        }

        if (found.Count == 0)
        {
            return Empty;
        }

        // Prefer a web project as primary since that is what the final image usually runs.
        var projects = found.Select(ProjectInfo.Load).OrderByDescending(p => p.IsWeb).ToList();
        return new DotnetContext(projects);
    }
}
