using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class StageScopeTests
{
    [Fact]
    public void Env_OverridesArgOfSameName_InScope()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nARG V=1\nENV V=2\nENV W=$V\n");
        Assert.Equal("2", df.Stages[0].Env["W"]);
    }

    [Fact]
    public void GlobalArg_CanReferenceEarlierGlobalArg()
    {
        var df = DockerfileParser.Parse("ARG A=x\nARG B=${A}y\nFROM alpine:3.20\n");
        Assert.Equal("xy", df.GlobalArgs["B"]);
    }

    [Fact]
    public void GlobalArgWithoutDefault_IsNullAndFromStaysUnresolved()
    {
        var df = DockerfileParser.Parse("ARG TAG\nFROM img:${TAG}\n");
        Assert.Null(df.GlobalArgs["TAG"]);
        Assert.Equal("img:${TAG}", df.Stages[0].BaseImage);
        Assert.True(df.Stages[0].Image.HasUnresolvedVariables);
    }

    [Fact]
    public void ArgDefaultOperator_InFrom()
    {
        var df = DockerfileParser.Parse("FROM img:${TAG:-8.0}\n");
        Assert.Equal("img:8.0", df.Stages[0].BaseImage);
    }

    [Fact]
    public void ChildStage_InheritsParentEnv_ButNotParentArgs()
    {
        var df = DockerfileParser.Parse("FROM a AS b\nARG X=1\nENV Y=2\nFROM b\n");
        var child = df.Stages[1];
        Assert.Equal("2", child.Env["Y"]);
        Assert.False(child.Args.ContainsKey("X"));
    }

    [Fact]
    public void ChildStage_ImageComesFromParent()
    {
        var df = DockerfileParser.Parse("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nFROM build\n");
        Assert.Same(df.Stages[0].Image, df.Stages[1].Image);
    }

    [Fact]
    public void FindStage_ByAliasCaseInsensitive()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS Build\nFROM alpine:3.20\n");
        Assert.Same(df.Stages[0], df.FindStage("build"));
        Assert.Same(df.Stages[0], df.FindStage("BUILD"));
    }

    [Fact]
    public void FindStage_ByIndex()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS a\nFROM alpine:3.20\n");
        Assert.Same(df.Stages[1], df.FindStage("1"));
    }

    [Fact]
    public void FindStage_IndexOutOfRange_ReturnsNull()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS a\nFROM alpine:3.20\n");
        Assert.Null(df.FindStage("5"));
    }

    [Fact]
    public void FindStage_NegativeOrSigned_ReturnsNull()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS a\nFROM alpine:3.20\n");
        Assert.Null(df.FindStage("-1"));
        Assert.Null(df.FindStage("+1"));
    }

    [Fact]
    public void FindStage_UnknownName_ReturnsNull()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS a\n");
        Assert.Null(df.FindStage("missing"));
    }

    [Fact]
    public void FinalStage_IsLastStage_AndNullWhenNoFrom()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS a\nFROM alpine:3.20 AS b\n");
        Assert.Same(df.Stages[1], df.FinalStage);

        var empty = DockerfileParser.Parse("ARG X=1\n");
        Assert.Empty(empty.Stages);
        Assert.Null(empty.FinalStage);
    }

    [Fact]
    public void OfKind_IsCaseInsensitive_AndOfKindInherited_ListsParentFirst()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS base\nUSER app\nFROM base\nUSER root\n");
        var child = df.Stages[1];
        Assert.Equal("USER", Assert.Single(child.OfKind("user")).Keyword);

        var inherited = child.OfKindInherited("USER").Select(i => i.Arguments).ToList();
        Assert.Equal(["app", "root"], inherited);
    }

    [Fact]
    public void DisplayName_UsesAliasOrHashIndex()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 AS named\nFROM alpine:3.20\n");
        Assert.Equal("named", df.Stages[0].DisplayName);
        Assert.Equal("#1", df.Stages[1].DisplayName);
    }

    [Fact]
    public void Instruction_LineAndEndLine_CoverContinuations()
    {
        // The RUN precedes FROM, so it is not in a stage; it is read from the full instruction list.
        var df = DockerfileParser.Parse("# leading comment\nRUN a \\\n  b \\\n  c\n");
        var run = Assert.Single(df.Instructions, i => i.Keyword == "RUN");
        Assert.Equal(2, run.Line);
        Assert.Equal(4, run.EndLine);
    }

    [Fact]
    public void FromWithoutImage_ReportsErrorAndUsesScratch()
    {
        var df = DockerfileParser.Parse("FROM\n");
        Assert.Equal("FROM requires an image.", Assert.Single(df.Errors).Message);
        Assert.Equal("scratch", df.Stages[0].BaseImage);
    }

    [Fact]
    public void FromWithExtraTokens_ReportsError()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20 extra\n");
        var error = Assert.Single(df.Errors);
        Assert.Equal(1, error.Line);
        Assert.Contains("Unexpected tokens after FROM image", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyEnvForm_KeepsMultiWordValue()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nENV MSG hello big world\n");
        Assert.Equal("hello big world", df.Stages[0].Env["MSG"]);
    }
}
