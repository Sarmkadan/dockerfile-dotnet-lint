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
}
