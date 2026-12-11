using System.Text;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class ParserRobustnessTests
{
    [Fact]
    public void Split_UnbalancedQuote_ReturnsRestAsOneToken()
    {
        Assert.Equal<string>(["echo", "a b  c"], Tokenizer.Split("echo \"a b  c"));
    }

    [Fact]
    public void Split_InvalidJson_IsSplitAsShellForm()
    {
        Assert.False(Tokenizer.TryParseExecForm("[\"a\", \"b\"", out _));
        Assert.Equal<string>(["[a,", "b"], Tokenizer.Split("[\"a\", \"b\""));
    }

    [Fact]
    public void Split_TabsAndMixedWhitespace_SeparateTokens()
    {
        Assert.Equal<string>(["a", "b", "c"], Tokenizer.Split("\ta\t \tb\t\tc\t"));
    }

    [Fact]
    public void Split_EmptyAndWhitespaceOnly_ReturnsNoTokens()
    {
        Assert.Empty(Tokenizer.Split(string.Empty));
        Assert.Empty(Tokenizer.Split(" \t "));
        Assert.Empty(Tokenizer.Split("[]"));
    }

    [Fact]
    public void Parse_UnterminatedDoubleQuote_ReportsErrorOnInstructionLine()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN echo \"hello\nRUN echo world\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(2, error.Line);
        Assert.Contains("quote", error.Message, StringComparison.OrdinalIgnoreCase);
        var run = df.Stages[0].Instructions[0];
        Assert.Equal(2, run.Line);
        Assert.Equal(2, run.EndLine);
    }

    [Fact]
    public void Parse_UnterminatedSingleQuote_ReportsErrorOnInstructionLine()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nENV A=1\nRUN echo 'it\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(3, error.Line);
        Assert.Contains("quote", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("RUN echo \\\"hi\\\"")]
    [InlineData("RUN echo \\'hi")]
    [InlineData("RUN echo \"it's\"")]
    public void Parse_EscapedOrNestedQuotes_AreNotReportedAsUnterminated(string instruction)
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\n" + instruction + "\n");
        Assert.Empty(df.Errors);
    }

    [Fact]
    public void Parse_InvalidJsonExecForm_FallsBackToShellForm()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCMD [\"echo\", \"hi\"\n");
        var cmd = Assert.Single(df.Stages[0].Instructions);
        Assert.False(cmd.IsExecForm);
        Assert.Equal<string>(["[echo,", "hi"], cmd.Tokens);
        Assert.Equal(2, cmd.Line);
        Assert.Equal(2, cmd.EndLine);
        Assert.Empty(df.Errors);
    }

    [Theory]
    [InlineData("CMD [\"a\", 1]")]
    [InlineData("CMD [\"a\", null]")]
    [InlineData("CMD [ -f /x ]")]
    public void Parse_NonStringJsonArray_FallsBackToShellForm(string instruction)
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\n" + instruction + "\n");
        Assert.False(Assert.Single(df.Stages[0].Instructions).IsExecForm);
        Assert.Empty(df.Errors);
    }

    [Fact]
    public void Parse_FromWithoutImage_ReportsErrorOnFromLine()
    {
        var df = DockerfileParser.Parse("# header\n\nFROM   \nRUN echo a\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(3, error.Line);
        Assert.Contains("FROM requires an image", error.Message, StringComparison.Ordinal);
        Assert.Single(df.Stages);
        Assert.Equal(3, df.Stages[0].From.Line);
        Assert.Equal(4, df.Stages[0].Instructions[0].Line);
    }

    [Fact]
    public void Parse_FromWithOnlyFlags_ReportsMissingImage()
    {
        var df = DockerfileParser.Parse("FROM --platform=linux/amd64\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(1, error.Line);
        Assert.Contains("FROM requires an image", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_FromAsWithoutAlias_ReportsErrorOnFromLine()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nFROM alpine:3.20 AS\nRUN echo a\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(2, error.Line);
        Assert.Contains("AS requires a stage name", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, df.Stages.Count);
        Assert.Null(df.Stages[1].Name);
        Assert.Equal(3, df.Stages[1].Instructions[0].Line);
    }

    [Fact]
    public void Parse_Utf8BomAtFileStart_IsIgnored()
    {
        var df = DockerfileParser.Parse("\uFEFFFROM alpine:3.20 AS build\nRUN echo a\n");
        Assert.Empty(df.Errors);
        var from = Assert.Single(df.Stages).From;
        Assert.Equal("FROM", from.Keyword);
        Assert.Equal(1, from.Line);
        Assert.Equal("build", df.Stages[0].Name);
    }

    [Fact]
    public void Parse_Utf8BomBeforeEscapeDirective_StillHonoursDirective()
    {
        var df = DockerfileParser.Parse("\uFEFF# escape=`\nFROM mcr.microsoft.com/windows/nanoserver:ltsc2022\nCOPY a.txt `\n  C:\\app\\\n");
        Assert.Empty(df.Errors);
        Assert.Equal(@"a.txt C:\app\", Assert.Single(df.Stages[0].Instructions).Arguments);
    }

    [Fact]
    public void Parse_TabsAsSeparators_ActLikeSpaces()
    {
        var df = DockerfileParser.Parse("FROM\talpine:3.20\tAS\tbuild\nRUN\techo\ta\t\tb\n");
        Assert.Empty(df.Errors);
        Assert.Equal("build", df.Stages[0].Name);
        var run = Assert.Single(df.Stages[0].Instructions);
        Assert.Equal("echo a b", run.Arguments);
        Assert.Equal(2, run.Line);
        Assert.Equal(2, run.EndLine);
    }

    [Fact]
    public void Parse_TabsInContinuation_ActLikeSpaces()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN\tapk add \\\n\tcurl \\\n\tgit\n");
        Assert.Empty(df.Errors);
        var run = Assert.Single(df.Stages[0].Instructions);
        Assert.Equal("apk add curl git", run.Arguments);
        Assert.Equal(2, run.Line);
        Assert.Equal(4, run.EndLine);
    }

    [Fact]
    public void Parse_EscapeDirectiveAfterComment_IsIgnored()
    {
        var df = DockerfileParser.Parse("# just a comment\n# escape=`\nFROM alpine:3.20\nRUN echo a `\n  b\n");
        var run = Assert.Single(df.Stages[0].Instructions, i => i.Keyword == "RUN");
        Assert.Equal("echo a `", run.Arguments);
        Assert.Equal(4, run.Line);
        Assert.Equal(4, run.EndLine);
        var error = Assert.Single(df.Errors);
        Assert.Equal(5, error.Line);
        Assert.Contains("Unknown instruction 'B'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_EscapeDirectiveAfterBlankLine_IsIgnored()
    {
        var df = DockerfileParser.Parse("\n# escape=`\nFROM alpine:3.20\nRUN echo a \\\n  b\n");
        var run = Assert.Single(df.Stages[0].Instructions);
        Assert.Equal("echo a b", run.Arguments);
        Assert.Equal(4, run.Line);
        Assert.Equal(5, run.EndLine);
        Assert.Empty(df.Errors);
    }

    [Fact]
    public void Parse_EmptyFile_ProducesNoInstructionsOrErrors()
    {
        var df = DockerfileParser.Parse(string.Empty);
        Assert.Empty(df.Instructions);
        Assert.Empty(df.Stages);
        Assert.Empty(df.Errors);
    }

    [Theory]
    [InlineData("\n\n\r\n   \n")]
    [InlineData("# one\n# two\n\n\t# three\n")]
    [InlineData("# escape=`\n# comment only\n# escape=`\n")]
    public void Parse_CommentsAndBlankLinesOnly_ProducesNoInstructionsOrErrors(string text)
    {
        var df = DockerfileParser.Parse(text);
        Assert.Empty(df.Instructions);
        Assert.Empty(df.Stages);
        Assert.Empty(df.Errors);
    }

    [Fact]
    public void Parse_LargeGeneratedFile_KeepsLineNumbersAndReportsErrorsAccurately()
    {
        const int totalLines = 10_000;
        var lines = new List<string>(totalLines) { "FROM alpine:3.20 AS build" };
        for (var line = 2; line < 5_000; line++)
        {
            lines.Add($"ENV V{line}=value{line}");
        }

        lines.Add("BOGUS one");
        for (var line = 5_001; line < 9_999; line++)
        {
            lines.Add($"ENV V{line}=value{line}");
        }

        lines.Add("RUN echo first \\");
        lines.Add("  && echo last");
        Assert.Equal(totalLines, lines.Count);

        var df = DockerfileParser.Parse(string.Join('\n', lines) + "\n");

        var error = Assert.Single(df.Errors);
        Assert.Equal(5_000, error.Line);
        Assert.Contains("Unknown instruction 'BOGUS'", error.Message, StringComparison.Ordinal);

        var stage = Assert.Single(df.Stages);
        Assert.Equal("build", stage.Name);
        Assert.Equal("value9998", stage.Env["V9998"]);

        var run = stage.Instructions[^1];
        Assert.Equal("RUN", run.Keyword);
        Assert.Equal("echo first && echo last", run.Arguments);
        Assert.Equal(9_999, run.Line);
        Assert.Equal(totalLines, run.EndLine);

        var env = stage.Instructions[^2];
        Assert.Equal("ENV", env.Keyword);
        Assert.Equal(9_998, env.Line);
        Assert.Equal(9_998, env.EndLine);
    }

    [Fact]
    public void Parse_LargeFileWithCrLfAndTrailingContinuation_ReportsEndOfFileError()
    {
        var sb = new StringBuilder("FROM alpine:3.20\r\n");
        for (var line = 2; line <= 10_000; line++)
        {
            sb.Append("RUN echo ").Append(line).Append("\r\n");
        }

        sb.Append("RUN echo tail \\\r\n");
        var df = DockerfileParser.Parse(sb.ToString());

        var error = Assert.Single(df.Errors);
        Assert.Equal(10_001, error.Line);
        Assert.Contains("line continuation", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10_000, df.Stages[0].Instructions.Count);
        var last = df.Stages[0].Instructions[^1];
        Assert.Equal(10_001, last.Line);
        Assert.Equal(10_001, last.EndLine);
    }
}
