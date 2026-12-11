using System.Text.Json;
using DockerfileDotnetLint.Output;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class JsonFormatterTests
{
    [Fact]
    public void Json_Empty_IsEmptyArray()
    {
        using var doc = JsonDocument.Parse(DiagnosticFormatter.Json("Dockerfile", []));

        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(0, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public void Json_Fields_HaveStableNamesAndValues()
    {
        var diagnostic = new Diagnostic("DNL004", Severity.Warning, "m \"q\"", 7, "final");

        using var doc = JsonDocument.Parse(DiagnosticFormatter.Json("a/Dockerfile", [diagnostic]));

        var item = doc.RootElement[0];
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal(["file", "line", "ruleId", "severity", "stage", "message"], item.EnumerateObject().Select(p => p.Name).ToList());
        Assert.Equal("a/Dockerfile", item.GetProperty("file").GetString());
        Assert.Equal(7, item.GetProperty("line").GetInt32());
        Assert.Equal("warning", item.GetProperty("severity").GetString());
        Assert.Equal("final", item.GetProperty("stage").GetString());
        Assert.Equal("m \"q\"", item.GetProperty("message").GetString());
    }

    [Fact]
    public void Json_NullStage_IsJsonNull()
    {
        var diagnostic = new Diagnostic("DNL000", Severity.Error, "bad", 1, null);

        using var doc = JsonDocument.Parse(DiagnosticFormatter.Json("Dockerfile", [diagnostic]));

        Assert.Equal(JsonValueKind.Null, doc.RootElement[0].GetProperty("stage").ValueKind);
    }

    [Theory]
    [InlineData(Severity.Info, "info")]
    [InlineData(Severity.Warning, "warning")]
    [InlineData(Severity.Error, "error")]
    public void Json_Severities_AreLowerCase(Severity severity, string expected)
    {
        var diagnostic = new Diagnostic("DNL001", severity, "m", 1, null);

        using var doc = JsonDocument.Parse(DiagnosticFormatter.Json("Dockerfile", [diagnostic]));

        Assert.Equal(expected, doc.RootElement[0].GetProperty("severity").GetString());
    }

    [Fact]
    public void Format_IsCaseInsensitive()
    {
        IReadOnlyList<Diagnostic> diagnostics = [new Diagnostic("DNL001", Severity.Error, "m", 2, null)];

        Assert.Equal(DiagnosticFormatter.Json("p", diagnostics), DiagnosticFormatter.Format("JSON", "p", diagnostics));
        Assert.Equal(DiagnosticFormatter.Text("p", diagnostics), DiagnosticFormatter.Format("Text", "p", diagnostics));
    }

    [Fact]
    public void Format_Unknown_ThrowsArgumentException()
    {
        var ex = Assert.Throws<ArgumentException>(() => DiagnosticFormatter.Format("xml", "p", []));

        Assert.Equal("format", ex.ParamName);
        Assert.Contains("xml", ex.Message, StringComparison.Ordinal);
    }
}
