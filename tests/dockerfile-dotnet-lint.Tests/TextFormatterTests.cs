using DockerfileDotnetLint.Output;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class TextFormatterTests
{
    [Fact]
    public void Text_EscapeSequenceInImage_IsNeutralised()
    {
        var diags = TestUtil.Lint("FROM evil\u001b[2J\n");

        var text = DiagnosticFormatter.Text("Dockerfile", diags);

        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
        Assert.Contains("\\u001B[2J", text, StringComparison.Ordinal);
        Assert.Equal(diags.Count + 1, text.Count(c => c == '\n'));
    }

    [Fact]
    public void Text_NewlineInPath_IsEscaped()
    {
        var text = DiagnosticFormatter.Text("a\nb", [new Diagnostic("DNL003", Severity.Warning, "msg", 3, null)]);

        Assert.StartsWith("a\\u000Ab:", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_BidiOverride_IsEscaped()
    {
        var text = DiagnosticFormatter.Text("Dockerfile", [new Diagnostic("DNL003", Severity.Warning, "x‮y", 3, null)]);

        Assert.Contains("x\\u202Ey", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_PlainMessage_IsUnchanged()
    {
        var text = DiagnosticFormatter.Text("Dockerfile", [new Diagnostic("DNL003", Severity.Warning, "msg", 3, null)]);

        Assert.Equal("Dockerfile:3: warning DNL003: msg\n1 problem(s) found.\n", text);
    }

    [Fact]
    public void Text_NoDiagnostics_SaysNoProblems()
    {
        Assert.Equal("No problems found.\n", DiagnosticFormatter.Text("Dockerfile", []));
    }
}
