using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class DockerfileParserTests
{
    [Fact]
    public void Parse_LineContinuations_JoinsIntoOneInstruction()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN apk add \\\n    curl \\\n    git\n");
        var run = Assert.Single(df.Stages[0].Instructions);
        Assert.Equal("RUN", run.Keyword);
        Assert.Equal("apk add curl git", run.Arguments);
        Assert.Equal(2, run.Line);
        Assert.Equal(4, run.EndLine);
    }

    [Fact]
    public void Parse_CommentsAndBlankLinesInsideContinuation_AreSkipped()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN echo a \\\n# a comment\n\n    && echo b\n");
        Assert.Equal("echo a && echo b", Assert.Single(df.Stages[0].Instructions).Arguments);
    }

    [Fact]
    public void Parse_EscapeDirective_UsesBacktick()
    {
        var df = DockerfileParser.Parse("# escape=`\nFROM mcr.microsoft.com/windows/nanoserver:ltsc2022\nCOPY a.txt `\n  C:\\app\\\n");
        var copy = Assert.Single(df.Stages[0].Instructions);
        Assert.Equal(@"a.txt C:\app\", copy.Arguments);
    }

    [Fact]
    public void Parse_MultiStage_RecordsAliasesAndParents()
    {
        var df = DockerfileParser.Parse("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nRUN dotnet build\nFROM build as test\nRUN dotnet test\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n");
        Assert.Equal(3, df.Stages.Count);
        Assert.Equal("build", df.Stages[0].Name);
        Assert.Same(df.Stages[0], df.Stages[1].Parent);
        Assert.Equal("sdk", df.Stages[1].Image.Flavor);
        Assert.Null(df.FinalStage!.Name);
        Assert.Same(df.Stages[1], df.FindStage("TEST"));
        Assert.Same(df.Stages[2], df.FindStage("2"));
    }

    [Fact]
    public void Parse_DuplicateStageName_ReportsError()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS build\nFROM alpine:3.20 AS BUILD\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(2, error.Line);
        Assert.Contains("Duplicate stage name 'BUILD'", error.Message, StringComparison.Ordinal);
        Assert.Contains("line 1", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, df.Stages.Count);
    }

    [Fact]
    public void Parse_InvalidStageName_ReportsErrorAndClearsName()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS 1bad\n");
        var error = Assert.Single(df.Errors);
        Assert.Contains("Invalid stage name '1bad'", error.Message, StringComparison.Ordinal);
        Assert.Null(df.Stages[0].Name);
    }

    [Fact]
    public void Parse_ExtraTokensAfterAlias_ReportsError()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS build extra\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(1, error.Line);
        Assert.Equal("build", df.Stages[0].Name);
    }

    [Fact]
    public void Parse_ValidAliases_HaveNoErrors()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS build-env\nFROM alpine:3.20 AS final_1\nFROM alpine:3.20 AS Publish.v2\n");
        Assert.Empty(df.Errors);
        Assert.Equal("Publish.v2", df.Stages[2].Name);
    }

    [Fact]
    public void Parse_PlatformFlag_IsExposedAndSubstituted()
    {
        var df = DockerfileParser.Parse("ARG P=linux/arm64\nFROM --platform=$P alpine:3.20 AS b\nFROM b\n");
        Assert.Empty(df.Errors);
        Assert.Equal("linux/arm64", df.Stages[0].Platform);
        Assert.Equal("linux/arm64", df.Stages[1].Platform);

        var unresolved = DockerfileParser.Parse("FROM --platform=$BUILDPLATFORM alpine:3.20\n");
        Assert.Equal("$BUILDPLATFORM", unresolved.Stages[0].Platform);
    }

    [Fact]
    public void Parse_GlobalArg_IsSubstitutedInFrom()
    {
        var df = DockerfileParser.Parse("ARG TAG=9.0\nARG IMG=mcr.microsoft.com/dotnet/aspnet\nFROM ${IMG}:$TAG\n");
        Assert.Equal("mcr.microsoft.com/dotnet/aspnet:9.0", df.Stages[0].BaseImage);
        Assert.Equal("9.0", df.Stages[0].Image.Tag);
    }

    [Fact]
    public void Parse_StageArg_IsNotVisibleInLaterFrom()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nARG TAG=8.0\nFROM mcr.microsoft.com/dotnet/aspnet:${TAG}\n");
        Assert.True(df.Stages[1].Image.HasUnresolvedVariables);
    }

    [Fact]
    public void Parse_BareArgInsideStage_InheritsGlobalDefault()
    {
        var df = DockerfileParser.Parse("ARG VERSION=1.2\nFROM alpine:3.20\nARG VERSION\nARG OTHER\n");
        Assert.Equal("1.2", df.Stages[0].Args["VERSION"]);
        Assert.Null(df.Stages[0].Args["OTHER"]);
    }

    [Fact]
    public void Parse_EnvForms_AreBothSupportedAndInherited()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS base\nENV A=1 B=\"two words\"\nENV LEGACY some value\nFROM base\nENV C=${A}x\n");
        var env = df.Stages[1].Env;
        Assert.Equal("1", env["A"]);
        Assert.Equal("two words", env["B"]);
        Assert.Equal("some value", env["LEGACY"]);
        Assert.Equal("1x", env["C"]);
    }

    [Fact]
    public void Parse_InstructionBeforeFrom_ReportsError()
    {
        var df = DockerfileParser.Parse("RUN echo hi\nFROM alpine:3.20\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void Parse_TrailingContinuationAtEof_ReportsErrorButKeepsInstruction()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN echo \\");
        Assert.Single(df.Errors);
        Assert.Equal("RUN", df.Stages[0].Instructions[0].Keyword);
    }

    [Fact]
    public void Parse_CrLfAndLowercaseKeywords_AreNormalised()
    {
        var df = DockerfileParser.Parse("from alpine:3.20 as base\r\nrun echo hi\r\n");
        Assert.Equal("base", df.Stages[0].Name);
        Assert.Equal("RUN", df.Stages[0].Instructions[0].Keyword);
    }

    [Fact]
    public void Substitute_DefaultAndAlternateOperators_Work()
    {
        var scope = new Dictionary<string, string?> { ["SET"] = "v", ["EMPTY"] = "" };
        Assert.Equal("v|d|x|", DockerfileParser.Substitute("${SET:-z}|${MISSING:-d}|${SET:+x}|${EMPTY:+y}", scope));
        Assert.Equal("$UNKNOWN", DockerfileParser.Substitute("$UNKNOWN", scope));
    }

    [Fact]
    public void Substitute_EmptyValue_ExpandsToEmpty()
    {
        var scope = new Dictionary<string, string?> { ["EMPTY"] = "" };
        Assert.Equal("ab", DockerfileParser.Substitute("a${EMPTY}b", scope));
        Assert.Equal("a-b", DockerfileParser.Substitute("a$EMPTY-b", scope));
    }

    [Fact]
    public void Substitute_DeclaredWithoutDefault_StaysVerbatim()
    {
        var scope = new Dictionary<string, string?> { ["DECL"] = null };
        Assert.Equal("$DECL", DockerfileParser.Substitute("$DECL", scope));
    }

    [Fact]
    public void Substitute_ColonlessOperators()
    {
        var scope = new Dictionary<string, string?> { ["EMPTY"] = "" };
        Assert.Equal("|d|alt|", DockerfileParser.Substitute("${EMPTY-d}|${MISSING-d}|${EMPTY+alt}|${MISSING+alt}", scope));
    }

    [Fact]
    public void Substitute_NestedDefault()
    {
        var scope = new Dictionary<string, string?> { ["SET"] = "v" };
        Assert.Equal("v", DockerfileParser.Substitute("${MISSING:-${SET}}", scope));
    }

    [Fact]
    public void Substitute_EscapedDollar()
    {
        var scope = new Dictionary<string, string?> { ["SET"] = "v" };
        Assert.Equal("$SET", DockerfileParser.Substitute("\\$SET", scope));
    }

    [Theory]
    [InlineData("${SET")]
    [InlineData("$")]
    [InlineData("$1")]
    [InlineData("${}")]
    public void Substitute_Malformed_DoesNotThrow(string input)
    {
        var scope = new Dictionary<string, string?> { ["SET"] = "v" };
        Assert.Equal(input, DockerfileParser.Substitute(input, scope));
    }

    [Fact]
    public void Substitute_RandomInput_NeverThrows()
    {
        const string alphabet = "${}:-+\\a_1";
        var scope = new Dictionary<string, string?> { ["a"] = "", ["a_1"] = "x", ["n"] = null };
        var random = new Random(1234);
        for (var i = 0; i < 2000; i++)
        {
            var chars = new char[random.Next(0, 24)];
            for (var j = 0; j < chars.Length; j++)
            {
                chars[j] = alphabet[random.Next(alphabet.Length)];
            }

            var input = new string(chars);
            var result = DockerfileParser.Substitute(input, scope);
            if (!input.Contains('$', StringComparison.Ordinal))
            {
                Assert.Equal(input, result);
            }
        }
    }

    [Fact]
    public void Parse_EmptyEnv_IsSubstituted()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nENV A=\"\"\nENV B=x${A}y\n");
        Assert.Equal("xy", df.Stages[0].Env["B"]);
    }

    [Fact]
    public void Instruction_ExecFormAndFlags_AreTokenised()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY --from=build --chown=app:app /out ./\nCMD [\"dotnet\", \"App.dll\"]\n");
        var copy = df.Stages[0].Instructions[0];
        Assert.Equal("build", copy.GetFlag("from"));
        Assert.Equal("app:app", copy.GetFlag("chown"));
        Assert.Equal(["/out", "./"], copy.PositionalTokens);
        var cmd = df.Stages[0].Instructions[1];
        Assert.True(cmd.IsExecForm);
        Assert.Equal(["dotnet", "App.dll"], cmd.Tokens);
    }

    [Fact]
    public void Tokens_ExecFormWithNull_FallsBackToShellForm()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY [null, \"/app\"]\n");
        var copy = df.Stages[0].Instructions[0];
        Assert.False(copy.IsExecForm);
        Assert.All(copy.Tokens, t => Assert.NotNull(t));
        TestUtil.Lint("FROM alpine:3.20\nCOPY [null, \"/app\"]\nADD [null, \"x\"]\n");
    }

    [Fact]
    public void IsExecForm_ShellTest_IsFalse()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN [ -f /app/x ] && echo ok\n");
        var run = df.Stages[0].Instructions[0];
        Assert.False(run.IsExecForm);
        Assert.Equal("[", run.Tokens[0]);
    }

    [Fact]
    public void IsExecForm_NumbersArray_IsFalse()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCMD [1, 2]\n");
        Assert.False(df.Stages[0].Instructions[0].IsExecForm);
    }

    [Fact]
    public void IsExecForm_EmptyArray_IsTrue()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCMD []\n");
        var cmd = df.Stages[0].Instructions[0];
        Assert.True(cmd.IsExecForm);
        Assert.Empty(cmd.Tokens);
    }

    [Fact]
    public void Parse_MissingContinuation_ReportsUnknownInstruction()
    {
        var df = DockerfileParser.Parse("FROM mcr.microsoft.com/dotnet/sdk:8.0\nRUN dotnet restore\n    && dotnet publish -c Release\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(3, error.Line);
        Assert.Contains("Unknown instruction '&&'", error.Message, StringComparison.Ordinal);
        Assert.Contains("line continuation", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_TypoKeyword_ReportsUnknownInstruction()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUNN echo hi\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(2, error.Line);
        Assert.Equal("Unknown instruction 'RUNN'.", error.Message);
        Assert.Single(df.Stages[0].Instructions);
    }

    [Fact]
    public void Parse_UnknownBeforeFrom_ReportsSingleError()
    {
        var df = DockerfileParser.Parse("COPPY a b\nFROM alpine:3.20\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void Parse_AllValidKeywords_NoErrors()
    {
        const string df = """
            from alpine:3.20
            arg VERSION=1
            add a.txt /a
            cmd ["sh"]
            copy b.txt /b
            entrypoint ["sh"]
            env A=1
            expose 8080
            healthcheck NONE
            label a=b
            maintainer me
            onbuild RUN echo hi
            run echo hi
            shell ["/bin/sh", "-c"]
            stopsignal SIGTERM
            user app
            volume /data
            workdir /app

            """;
        Assert.Empty(DockerfileParser.Parse(df).Errors);
    }

    [Fact]
    public void Parse_OnbuildWithInvalidTrigger_ReportsError()
    {
        var invalid = Assert.Single(DockerfileParser.Parse("FROM alpine:3.20\nONBUILD FROM x\n").Errors);
        Assert.Equal(2, invalid.Line);
        Assert.Equal("ONBUILD requires a valid trigger instruction.", invalid.Message);
        Assert.Empty(DockerfileParser.Parse("FROM alpine:3.20\nONBUILD COPY . /app\n").Errors);
    }

    [Fact]
    public void Parse_HeredocBody_DoesNotReportUnknownInstructions()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nRUN <<EOF\napt-get update\nEOF\n");
        Assert.DoesNotContain(df.Errors, e => e.Message.Contains("Unknown instruction", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_QuotedEnvValue_KeepsInnerWhitespace()
    {
        var df = DockerfileParser.Parse("FROM a\nENV G=\"hello   world\"\n");
        Assert.Equal("hello   world", df.Stages[0].Env["G"]);
    }

    [Fact]
    public void Parse_UnquotedWhitespace_IsStillCollapsed()
    {
        var df = DockerfileParser.Parse("FROM a\nRUN   apt-get    update\n");
        Assert.Equal("apt-get update", Assert.Single(df.Stages[0].Instructions).Arguments);
    }

    [Fact]
    public void Parse_UnterminatedQuote_DoesNotThrow()
    {
        var df = DockerfileParser.Parse("FROM a\nRUN echo \"abc  d\n");
        Assert.Equal("echo \"abc  d", Assert.Single(df.Stages[0].Instructions).Arguments);
    }

    [Fact]
    public void Parse_TabsOutsideQuotes_BecomeSingleSpace()
    {
        var df = DockerfileParser.Parse("FROM a\nRUN\techo\t\t\"a\tb\"\n");
        Assert.Equal("echo \"a\tb\"", Assert.Single(df.Stages[0].Instructions).Arguments);
    }
}
