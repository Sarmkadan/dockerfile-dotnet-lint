using System.IO.Enumeration;
using System.Xml;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Dotnet;

/// <summary>
/// What the linter knows about the .NET application being containerised.
/// </summary>
public sealed class DotnetContext
{
    /// <summary>An empty context, used when no project file could be found.</summary>
    public static readonly DotnetContext Empty = new([]);

    private const int MaxDiscoveredProjects = 64;
    private const int MaxScanDepth = 3;
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];
    private static readonly string[] ScanSkippedDirectories = ["bin", "obj", ".git", "node_modules"];
    private static readonly bool CaseInsensitivePaths = OperatingSystem.IsWindows();
    private static readonly StringComparison PathComparison = CaseInsensitivePaths ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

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

    /// <summary>Gets the distinct .NET versions the primary project targets, ascending; empty when unknown.</summary>
    public IReadOnlyList<Version> DotnetVersions => Primary?.DotnetVersions ?? [];

    /// <summary>Gets a value indicating whether the app is published self-contained (or native AOT).</summary>
    public bool SelfContained => Primary?.SelfContained ?? false;

    /// <summary>Loads explicitly named project files.</summary>
    public static DotnetContext FromProjects(IEnumerable<string> paths) =>
        new(paths.Select(ProjectInfo.Load).ToList());

    /// <summary>
    /// Discovers project files referenced by COPY/ADD sources in the Dockerfile, resolved relative
    /// to the build context directory. A leading slash is treated as the context root, and only
    /// files inside the context are read. <c>*</c> and <c>?</c> are expanded per path segment (no <c>**</c>),
    /// up to 64 projects. If no source names a project and the context is copied with <c>.</c>, the
    /// context is scanned to depth 3 and used only when it holds exactly one project or exactly one web
    /// project. Projects that cannot be read or parsed are skipped, and an empty result is returned
    /// when none remain.
    /// </summary>
    public static DotnetContext Discover(Dockerfile dockerfile, string contextDirectory)
    {
        ArgumentNullException.ThrowIfNull(dockerfile);
        var contextRoot = Path.GetFullPath(contextDirectory);
        var found = new List<string>();
        var copiesContextRoot = false;
        foreach (var instruction in dockerfile.Instructions.Where(i => i.Keyword is "COPY" or "ADD"))
        {
            if (instruction.GetFlag("from") is not null)
            {
                continue;
            }

            var tokens = instruction.PositionalTokens;
            foreach (var source in tokens.Take(Math.Max(0, tokens.Count - 1)))
            {
                if (source is "." or "./")
                {
                    copiesContextRoot = true;
                    continue;
                }

                if (!IsProjectPath(source) || found.Count >= MaxDiscoveredProjects)
                {
                    continue;
                }

                List<string> matches;
                try
                {
                    matches = ExpandSource(contextRoot, source);
                }
                catch (Exception e) when (e is ArgumentException or NotSupportedException)
                {
                    continue;
                }

                found.AddRange(matches
                    .Where(m => !found.Any(f => string.Equals(f, m, PathComparison)))
                    .Take(MaxDiscoveredProjects - found.Count)
                    .ToList());
            }
        }

        if (found.Count > 0)
        {
            var projects = LoadAll(found);
            return projects.Count == 0 ? Empty : new DotnetContext(projects);
        }

        if (!copiesContextRoot)
        {
            return Empty;
        }

        var scanned = new List<string>();
        ScanForProjects(contextRoot, 0, scanned);
        var candidates = LoadAll(scanned);
        var webCount = candidates.Count(p => p.IsWeb);
        return candidates.Count == 1 || webCount == 1 ? new DotnetContext(candidates) : Empty;
    }

    private static bool IsProjectPath(string path) =>
        ProjectExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static bool IsInside(string contextRoot, string path)
    {
        var prefix = contextRoot.EndsWith(Path.DirectorySeparatorChar) ? contextRoot : contextRoot + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, PathComparison);
    }

    /// <summary>Expands one COPY/ADD source to the existing project files it names, all inside the context.</summary>
    private static List<string> ExpandSource(string contextRoot, string source)
    {
        // Docker treats a leading slash as the context root, so it is stripped instead of making the path absolute.
        var segments = source.TrimStart('/', '\\').Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var current = new List<string> { contextRoot };
        for (var i = 0; i < segments.Length && current.Count > 0; i++)
        {
            var segment = segments[i];
            var isLast = i == segments.Length - 1;
            var next = new List<string>();
            foreach (var directory in current)
            {
                if (segment.Contains('*') || segment.Contains('?'))
                {
                    next.AddRange(EnumerateMatches(directory, segment, files: isLast));
                    continue;
                }

                var candidate = Path.GetFullPath(Path.Combine(directory, segment));
                if (IsInside(contextRoot, candidate))
                {
                    next.Add(candidate);
                }
            }

            current = next;
        }

        return current.Where(File.Exists).ToList();
    }

    private static List<string> EnumerateMatches(string directory, string pattern, bool files) =>
        ListEntries(directory, files)
            .Where(e => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(e), CaseInsensitivePaths))
            .ToList();

    private static void ScanForProjects(string directory, int depth, List<string> results)
    {
        foreach (var file in ListEntries(directory, files: true))
        {
            if (results.Count >= MaxDiscoveredProjects)
            {
                return;
            }

            if (IsProjectPath(file))
            {
                results.Add(file);
            }
        }

        if (depth == MaxScanDepth)
        {
            return;
        }

        foreach (var subdirectory in ListEntries(directory, files: false))
        {
            if (results.Count >= MaxDiscoveredProjects)
            {
                return;
            }

            if (!ScanSkippedDirectories.Contains(Path.GetFileName(subdirectory), StringComparer.OrdinalIgnoreCase))
            {
                ScanForProjects(subdirectory, depth + 1, results);
            }
        }
    }

    /// <summary>Lists the full paths of a directory's files or subdirectories in ordinal order; unreadable directories yield none.</summary>
    private static List<string> ListEntries(string directory, bool files)
    {
        try
        {
            var entries = files ? Directory.EnumerateFiles(directory) : Directory.EnumerateDirectories(directory);
            return entries.Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static List<ProjectInfo> LoadAll(IEnumerable<string> paths) =>
        paths.Select(TryLoad).OfType<ProjectInfo>().OrderByDescending(p => p.IsWeb).ToList();

    private static ProjectInfo? TryLoad(string path)
    {
        try
        {
            return ProjectInfo.Load(path);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
