using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

internal static class TestUtil
{
    public static string Fixture(params string[] parts) =>
        Path.Combine([AppContext.BaseDirectory, "Fixtures", .. parts]);

    public static IReadOnlyList<Diagnostic> Lint(string dockerfile, DotnetContext? dotnet = null) =>
        new Linter().Lint(DockerfileParser.Parse(dockerfile), dotnet);

    public static IReadOnlyList<string> Ids(string dockerfile, DotnetContext? dotnet = null) =>
        Lint(dockerfile, dotnet).Select(d => d.RuleId).ToList();

    public static DotnetContext Project(string tfm, bool selfContained = false) =>
        new([new ProjectInfo("App.csproj", [tfm], selfContained, false, true, null)]);
}
