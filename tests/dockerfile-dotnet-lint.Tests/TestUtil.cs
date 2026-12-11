using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

internal static class TestUtil
{
    public static string Fixture(params string[] parts) =>
        Path.Combine([AppContext.BaseDirectory, "Fixtures", .. parts]);

    /// <summary>Finds the repository root by walking up from the test binaries until the solution file is found.</summary>
    /// <exception cref="InvalidOperationException">No ancestor of the test output directory contains the solution file.</exception>
    public static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "dockerfile-dotnet-lint.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException(
            $"Could not locate the repository root: no parent of '{AppContext.BaseDirectory}' contains 'dockerfile-dotnet-lint.slnx'.");
    }

    public static IReadOnlyList<Diagnostic> Lint(string dockerfile, DotnetContext? dotnet = null) =>
        new Linter().Lint(DockerfileParser.Parse(dockerfile), dotnet);

    public static IReadOnlyList<string> Ids(string dockerfile, DotnetContext? dotnet = null) =>
        Lint(dockerfile, dotnet).Select(d => d.RuleId).ToList();

    public static DotnetContext Project(string tfm, bool selfContained = false) =>
        new([new ProjectInfo("App.csproj", [tfm], selfContained, false, true, null)]);
}
