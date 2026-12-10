using System.Text.Json;
using DockerfileDotnetLint.Output;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class SarifTests
{
    private static JsonDocument Parse(string path, params Diagnostic[] diagnostics) =>
        JsonDocument.Parse(DiagnosticFormatter.Sarif(path, diagnostics));

    private static JsonElement Rules(JsonElement root) =>
        root.GetProperty("runs")[0].GetProperty("tool").GetProperty("driver").GetProperty("rules");

    private static JsonElement Result(JsonElement root, int index = 0) =>
        root.GetProperty("runs")[0].GetProperty("results")[index];

    private static string ArtifactUri(JsonElement root, int index = 0) =>
        Result(root, index).GetProperty("locations")[0].GetProperty("physicalLocation")
            .GetProperty("artifactLocation").GetProperty("uri").GetString()!;

    [Fact]
    public void Sarif_ParseError_HasDescriptor()
    {
        using var doc = Parse("Dockerfile", new Diagnostic("DNL000", Severity.Error, "x", 0, null));
        var rules = Rules(doc.RootElement);
        var result = Result(doc.RootElement);

        Assert.Contains(rules.EnumerateArray(), r => r.GetProperty("id").GetString() == "DNL000");
        Assert.Equal(1, result.GetProperty("locations")[0].GetProperty("physicalLocation")
            .GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.Equal("DNL000", rules[result.GetProperty("ruleIndex").GetInt32()].GetProperty("id").GetString());
    }

    [Fact]
    public void Sarif_RuleIndex_MatchesRuleId()
    {
        using var doc = Parse(
            "Dockerfile",
            new Diagnostic("DNL001", Severity.Warning, "a", 1, null),
            new Diagnostic("DNL008", Severity.Warning, "b", 2, null));
        var rules = Rules(doc.RootElement);

        for (var i = 0; i < 2; i++)
        {
            var result = Result(doc.RootElement, i);
            var ruleId = result.GetProperty("ruleId").GetString();
            Assert.Equal(ruleId, rules[result.GetProperty("ruleIndex").GetInt32()].GetProperty("id").GetString());
        }
    }

    [Fact]
    public void Sarif_RelativePath_IsPercentEncoded()
    {
        using var doc = Parse("my dir/Dockerfile #1", new Diagnostic("DNL000", Severity.Error, "x", 1, null));
        Assert.Equal("my%20dir/Dockerfile%20%231", ArtifactUri(doc.RootElement));
    }

    [Fact]
    public void Sarif_BackslashPath_UsesForwardSlashes()
    {
        using var doc = Parse("src\\Api\\Dockerfile", new Diagnostic("DNL000", Severity.Error, "x", 1, null));
        Assert.Equal("src/Api/Dockerfile", ArtifactUri(doc.RootElement));
    }

    [Fact]
    public void Sarif_AbsolutePath_IsFileUri()
    {
        var p = Path.GetFullPath("Dockerfile");
        using var doc = Parse(p, new Diagnostic("DNL000", Severity.Error, "x", 1, null));
        Assert.Equal(new Uri(p).AbsoluteUri, ArtifactUri(doc.RootElement));
    }

    [Fact]
    public void Sarif_Driver_HasVersionAndHelpUris()
    {
        using var doc = Parse("Dockerfile", new Diagnostic("DNL000", Severity.Error, "x", 1, null));
        var driver = doc.RootElement.GetProperty("runs")[0].GetProperty("tool").GetProperty("driver");

        Assert.Matches(@"^\d+\.\d+\.\d+", driver.GetProperty("version").GetString()!);
        foreach (var rule in driver.GetProperty("rules").EnumerateArray())
        {
            Assert.True(rule.TryGetProperty("helpUri", out _), rule.GetProperty("id").GetString());
        }
    }

    [Fact]
    public void Sarif_Levels_MapInfoToNote()
    {
        using var doc = Parse("Dockerfile", new Diagnostic("DNL001", Severity.Info, "x", 1, null));
        Assert.Equal("note", Result(doc.RootElement).GetProperty("level").GetString());
    }
}
