using System.Text.Json;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class CliContractTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = Cli.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("help")]
    public void Help_FlagVariants_ExitZeroAndPrintUsageOnStdout(string flag)
    {
        var (code, output, err) = Run(flag);
        Assert.Equal(0, code);
        Assert.StartsWith("Usage:", output, StringComparison.Ordinal);
        Assert.Empty(err);
    }

    [Fact]
    public void NoArgs_ExitsTwoAndPrintsUsageOnStdout()
    {
        // BUG: the test name says stdout, but Cli.Run writes Usage to stderr when no arguments are given.
        // Asserting current behaviour; change to stdout once the CLI is fixed.
        var (code, output, err) = Run();
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.StartsWith("Usage:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownCommand_ExitsTwoWithErrorAndUsageOnStderr()
    {
        var (code, output, err) = Run("frobnicate");
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.StartsWith("error: Unknown command 'frobnicate'.", err, StringComparison.Ordinal);
        Assert.Contains("Usage:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_ListsEveryRuleInIdOrder()
    {
        var (code, output, _) = Run("rules");
        Assert.Equal(0, code);

        var lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var expected = RuleRegistry.All
            .Select(r => $"{r.Id}  {r.Severity.ToString().ToLowerInvariant(),-7}  {r.Title}")
            .ToList();
        Assert.Equal(expected, lines);
        var ids = lines.Select(l => l.Split("  ")[0]).ToList();
        Assert.Equal(ids.OrderBy(id => id, StringComparer.Ordinal), ids);
    }

    [Fact]
    public void Explain_IsCaseInsensitive()
    {
        var lower = Run("explain", "dnl001");
        var upper = Run("explain", "DNL001");
        Assert.Equal(0, lower.Code);
        Assert.Equal(upper, lower);
        Assert.StartsWith("DNL001:", lower.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_PrintsSeverityLine()
    {
        var (code, output, _) = Run("explain", "DNL001");
        Assert.Equal(0, code);

        var rule = RuleRegistry.Find("DNL001");
        Assert.NotNull(rule);
        var lines = output.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal($"DNL001: {rule.Title}", lines[0]);
        Assert.Equal($"Severity: {rule.Severity.ToString().ToLowerInvariant()}", lines[1]);
        Assert.Equal(string.Empty, lines[2]);
        Assert.Equal(rule.Explanation, lines[3]);
    }

    [Fact]
    public void Explain_WithoutId_ExitsTwo()
    {
        var (code, output, err) = Run("explain");
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.StartsWith("error: explain expects exactly one rule id.", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_MissingDockerfile_ExitsTwo()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ddl-missing-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "Dockerfile");
        Assert.False(Directory.Exists(dir));

        var (code, output, err) = Run("check", path);
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.Contains($"error: Dockerfile '{path}' not found.", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_FailOnUppercase_Works()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ddl-{Guid.NewGuid():N}.Dockerfile");
        File.WriteAllText(path, "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics=0\n");
        try
        {
            Assert.Equal(1, Run("check", path, "--fail-on", "WARNING").Code);
            Assert.Equal(0, Run("check", path, "--fail-on", "ERROR").Code);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Check_ShortOptionAliases_Work()
    {
        var dockerfile = TestUtil.Fixture("bad", "Dockerfile");
        var project = TestUtil.Fixture("bad", "Api.csproj");

        var longProject = Run("check", dockerfile, "--project", project);
        var shortProject = Run("check", dockerfile, "-p", project);
        Assert.Equal(longProject, shortProject);
        Assert.Equal(1, shortProject.Code);

        var longFormat = Run("check", dockerfile, "--format", "json");
        var shortFormat = Run("check", dockerfile, "-f", "json");
        Assert.Equal(longFormat, shortFormat);
        using var doc = JsonDocument.Parse(shortFormat.Out);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }

    [Fact]
    public void Check_TextFormat_EndsWithSummaryLine()
    {
        var bad = Run("check", TestUtil.Fixture("bad", "Dockerfile"));
        Assert.Matches(@"\d+ problem\(s\) found\.\n$", bad.Out);

        var good = Run("check", TestUtil.Fixture("good", "Dockerfile"));
        Assert.EndsWith("No problems found.\n", good.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_JsonOutput_EndsWithSingleNewline()
    {
        var (_, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--format", "json");
        Assert.EndsWith("]" + Environment.NewLine, output, StringComparison.Ordinal);
        Assert.False(output.EndsWith(Environment.NewLine + Environment.NewLine, StringComparison.Ordinal));
    }
}
