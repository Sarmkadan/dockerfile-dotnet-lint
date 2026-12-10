using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class DotnetContextTests
{
    [Fact]
    public void ProjectInfo_ReadsTfmAndWebSdk()
    {
        var p = ProjectInfo.Load(TestUtil.Fixture("good", "src", "Api", "Api.csproj"));
        Assert.Equal(new Version(8, 0), p.DotnetVersion);
        Assert.True(p.IsWeb);
        Assert.False(p.SelfContained);
    }

    [Fact]
    public void ProjectInfo_PublishAot_ImpliesSelfContained()
    {
        var p = ProjectInfo.Load(TestUtil.Fixture("selfcontained.csproj"));
        Assert.True(p.PublishAot);
        Assert.True(p.SelfContained);
        Assert.Equal(["net8.0", "net9.0"], p.TargetFrameworks);
        Assert.Equal("linux-x64", p.RuntimeIdentifier);
        Assert.False(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_FrameworkReference_CountsAsWeb()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><SelfContained>true</SelfContained></PropertyGroup><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /></ItemGroup></Project>", "x.csproj");
        Assert.True(p.IsWeb);
        Assert.True(p.SelfContained);
        Assert.Equal(new Version(10, 0), p.DotnetVersion);
    }

    [Fact]
    public void Discover_FindsCsprojFromCopyInstructions()
    {
        var dir = TestUtil.Fixture("good");
        var df = DockerfileParser.ParseFile(Path.Combine(dir, "Dockerfile"));
        var ctx = DotnetContext.Discover(df, dir);
        Assert.Single(ctx.Projects);
        Assert.Equal(new Version(8, 0), ctx.DotnetVersion);
    }

    [Fact]
    public void Discover_NoProjects_ReturnsEmpty()
    {
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY --from=build x.csproj .\nCOPY missing.csproj .\n");
        Assert.Same(DotnetContext.Empty, DotnetContext.Discover(df, TestUtil.Fixture()));
    }
}
