using System.Text.Json;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = Cli.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Check_GoodFixture_ExitsZero()
    {
        var (code, output, _) = Run("check", TestUtil.Fixture("good", "Dockerfile"));
        Assert.Equal(0, code);
        Assert.Contains("No problems found.", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_BadFixtureWithProject_ExitsOneAndReportsTfm()
    {
        var (code, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--project", TestUtil.Fixture("bad", "Api.csproj"));
        Assert.Equal(1, code);
        Assert.Contains("DNL001", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_JsonFormat_IsValidJsonArray()
    {
        var (_, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--format", "json");
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.True(doc.RootElement.GetArrayLength() > 0);
    }

    [Fact]
    public void Check_SarifFormat_HasRulesAndResults()
    {
        var (_, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--format", "sarif");
        using var doc = JsonDocument.Parse(output);
        var run = doc.RootElement.GetProperty("runs")[0];
        Assert.Equal("2.1.0", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal(RuleRegistry.All.Count + 1, run.GetProperty("tool").GetProperty("driver").GetProperty("rules").GetArrayLength());
        Assert.True(run.GetProperty("results").GetArrayLength() > 0);
    }

    [Fact]
    public void Check_FailOnError_IgnoresWarnings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ddl-{Guid.NewGuid():N}.Dockerfile");
        File.WriteAllText(path, "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics=0\n");
        try
        {
            Assert.Equal(1, Run("check", path).Code);
            Assert.Equal(0, Run("check", path, "--fail-on", "error").Code);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Check_FailOnNumeric_IsRejected()
    {
        var (code, _, err) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--fail-on", "7");
        Assert.Equal(2, code);
        Assert.Contains("Invalid --fail-on value '7'", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_FailOnList_IsRejected()
    {
        var (code, _, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--fail-on", "info,error");
        Assert.Equal(2, code);
    }

    [Fact]
    public void Check_FailOnNone_ExitsZero()
    {
        var (code, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--fail-on", "none");
        Assert.Equal(0, code);
        Assert.Contains("DNL001", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_OptionWithoutValue_ReportsMissingValue()
    {
        var (code, _, err) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--project");
        Assert.Equal(2, code);
        Assert.Contains("requires a value", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_EqualsForm_IsAccepted()
    {
        var (code, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--format=json");
        Assert.Equal(1, code);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }

    [Fact]
    public void Check_FormatIsCaseInsensitive()
    {
        var (_, output, _) = Run("check", TestUtil.Fixture("bad", "Dockerfile"), "--format", "JSON");
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }

    [Fact]
    public void Check_Help_PrintsUsageAndExitsZero()
    {
        var (code, output, _) = Run("check", "--help");
        Assert.Equal(0, code);
        Assert.StartsWith("Usage:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_DoubleDash_AllowsDashPrefixedFile()
    {
        var (code, _, err) = Run("check", "--", "-missing.Dockerfile");
        Assert.Equal(2, code);
        Assert.Contains("not found", err, StringComparison.Ordinal);
        Assert.DoesNotContain("Unexpected argument", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_KnownRule_PrintsExplanation()
    {
        var (code, output, _) = Run("explain", "dnl001");
        Assert.Equal(0, code);
        Assert.StartsWith("DNL001:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_Dnl000_DescribesParseProblems()
    {
        var (code, output, _) = Run("explain", "DNL000");
        Assert.Equal(0, code);
        Assert.StartsWith("DNL000:", output, StringComparison.Ordinal);
        Assert.Contains("Severity: error", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("dnl3")]
    [InlineData("DNL003")]
    [InlineData(" dnl003 ")]
    public void Explain_ShortIds_AreNormalised(string id)
    {
        var (code, output, _) = Run("explain", id);
        Assert.Equal(0, code);
        Assert.StartsWith("DNL003:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_UnknownId_ListsKnownRange()
    {
        var (code, _, err) = Run("explain", "DNL999");
        Assert.Equal(2, code);
        Assert.Contains("Known rules: DNL000-", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_TooManyDigits_IsUnknown()
    {
        var (code, _, _) = Run("explain", "DNL0030");
        Assert.Equal(2, code);
    }

    [Fact]
    public void Explain_Empty_IsUnknown()
    {
        var (code, _, _) = Run("explain", "");
        Assert.Equal(2, code);
    }

    [Theory]
    [InlineData("explain", "DNL999")]
    [InlineData("check", "does-not-exist.Dockerfile")]
    [InlineData("check", "x", "--format", "xml")]
    [InlineData("frobnicate")]
    public void InvalidInput_ExitsTwo(params string[] args)
    {
        var (code, _, err) = Run(args);
        Assert.Equal(2, code);
        Assert.Contains("error:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_NoArguments_WritesUsageToStderr()
    {
        var (code, output, err) = Run();
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.StartsWith("Usage:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_Help_WritesUsageToStdout()
    {
        var (code, output, _) = Run("--help");
        Assert.Equal(0, code);
        Assert.StartsWith("Usage:", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-V")]
    public void Run_Version_PrintsNameAndVersion(string flag)
    {
        var (code, output, _) = Run(flag);
        Assert.Equal(0, code);
        Assert.Matches(@"^dockerfile-dotnet-lint \d+\.\d+\.\d+", output);
        Assert.DoesNotContain("+", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_UnexpectedException_ReturnsThree()
    {
        using var stderr = new StringWriter();
        var code = Cli.Guard(() => throw new InvalidOperationException("boom"), stderr);
        Assert.Equal(3, code);
        Assert.Contains("internal error: InvalidOperationException: boom", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_IoException_ReturnsTwo()
    {
        using var stderr = new StringWriter();
        var code = Cli.Guard(() => throw new IOException("x"), stderr);
        Assert.Equal(2, code);
        Assert.Contains("error: x", stderr.ToString(), StringComparison.Ordinal);
    }
}
