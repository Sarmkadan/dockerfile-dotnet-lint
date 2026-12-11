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
    public void ProjectInfo_SdkElement_IsWeb()
    {
        var p = ProjectInfo.Parse("<Project><Sdk Name=\"Microsoft.NET.Sdk.Web\" Version=\"8.0.0\" /><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>", "x.csproj");
        Assert.True(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_ImportSdk_IsWeb()
    {
        var p = ProjectInfo.Parse("<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk.Web\" /><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk.Web\" /></Project>", "x.csproj");
        Assert.True(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_SdkWithVersionSuffix_IsWeb()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk.Web/8.0.100\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>", "x.csproj");
        Assert.True(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_SdkListWithSemicolon_IsWeb()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Foo.Sdk/1.0;Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>", "x.csproj");
        Assert.True(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_WorkerSdk_IsNotWeb()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk.Worker\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>", "x.csproj");
        Assert.False(p.IsWeb);
    }

    [Fact]
    public void ProjectInfo_DebugOnlySelfContained_IsIgnored()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><PropertyGroup Condition=\"'$(Configuration)' == 'Debug'\"><SelfContained>true</SelfContained><RuntimeIdentifier>win-x64</RuntimeIdentifier></PropertyGroup></Project>", "x.csproj");
        Assert.False(p.SelfContained);
        Assert.Null(p.RuntimeIdentifier);
    }

    [Fact]
    public void ProjectInfo_ReleaseConditionedSelfContained_IsKept()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><PropertyGroup Condition=\"'$(Configuration)' == 'Release'\"><SelfContained>true</SelfContained></PropertyGroup></Project>", "x.csproj");
        Assert.True(p.SelfContained);
    }

    [Fact]
    public void ProjectInfo_DebugConditionedTfm_DoesNotOverrideDefault()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><PropertyGroup Condition=\"'$(Configuration)' == 'Debug'\"><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>", "x.csproj");
        Assert.Equal(new Version(8, 0), p.DotnetVersion);
    }

    [Fact]
    public void ProjectInfo_PropertyLevelCondition_IsHonoured()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework><SelfContained Condition=\"'$(Configuration)' == 'Debug'\">true</SelfContained><RuntimeIdentifier Condition=\"'$(Configuration)' == 'Release'\">linux-x64</RuntimeIdentifier></PropertyGroup></Project>", "x.csproj");
        Assert.False(p.SelfContained);
        Assert.Equal("linux-x64", p.RuntimeIdentifier);
    }

    [Theory]
    [InlineData("netcoreapp3.1", "3.1")]
    [InlineData("net8.0-windows10.0.19041.0", "8.0")]
    [InlineData("net48", null)]
    [InlineData("netstandard2.1", null)]
    public void ProjectInfo_DotnetVersion_ParsesTfmForms(string tfm, string? expected)
    {
        var p = ProjectInfo.Parse(Csproj(tfm), "x.csproj");
        Assert.Equal(expected is null ? null : Version.Parse(expected), p.DotnetVersion);
    }

    [Fact]
    public void ProjectInfo_DotnetVersions_ListsAllTargets()
    {
        var p = ProjectInfo.Parse("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net9.0;netstandard2.0;net8.0</TargetFrameworks></PropertyGroup></Project>", "x.csproj");
        Assert.Equal([new Version(8, 0), new Version(9, 0)], p.DotnetVersions);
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

    [Fact]
    public void Discover_LeadingSlash_IsRelativeToContext()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, Path.Combine("src", "Api", "Api.csproj"), Csproj("net8.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY /src/Api/Api.csproj ./\n");
            var ctx = DotnetContext.Discover(df, root);
            Assert.Single(ctx.Projects);
            Assert.Equal(new Version(8, 0), ctx.DotnetVersion);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_ParentTraversal_IsIgnored()
    {
        var parent = NewTempDirectory();
        try
        {
            var root = Path.Combine(parent, "context");
            Directory.CreateDirectory(root);
            WriteFile(parent, "Outside.csproj", Csproj("net8.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY ../Outside.csproj .\n");
            Assert.Same(DotnetContext.Empty, DotnetContext.Discover(df, root));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void Discover_Wildcard_ExpandsMatches()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, Path.Combine("src", "A", "A.csproj"), Csproj("net8.0"));
            WriteFile(root, Path.Combine("src", "B", "B.csproj"), Csproj("net8.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY src/*/*.csproj ./\n");
            var ctx = DotnetContext.Discover(df, root);
            Assert.Equal(["A.csproj", "B.csproj"], ctx.Projects.Select(p => Path.GetFileName(p.Path)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_CopyDot_FindsSingleProject()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, Path.Combine("App", "App.csproj"), Csproj("net8.0"));
            WriteFile(root, Path.Combine("App", "obj", "x.csproj"), Csproj("net6.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY . .\n");
            var ctx = DotnetContext.Discover(df, root);
            var project = Assert.Single(ctx.Projects);
            Assert.Equal("App.csproj", Path.GetFileName(project.Path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_CopyDot_AmbiguousProjects_ReturnsEmpty()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, Path.Combine("A", "A.csproj"), Csproj("net8.0"));
            WriteFile(root, Path.Combine("B", "B.csproj"), Csproj("net8.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY . .\n");
            Assert.Same(DotnetContext.Empty, DotnetContext.Discover(df, root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_MalformedProject_IsSkipped()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, "Bad.csproj", "<Project");
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Bad.csproj .\n");
            Assert.Same(DotnetContext.Empty, DotnetContext.Discover(df, root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_FsProj_IsFound()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFile(root, "App.fsproj", Csproj("net8.0"));
            var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY App.fsproj .\n");
            var ctx = DotnetContext.Discover(df, root);
            Assert.Single(ctx.Projects);
            Assert.Equal(new Version(8, 0), ctx.DotnetVersion);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string NewTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnl-ctx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Csproj(string tfm) =>
        $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{tfm}</TargetFramework></PropertyGroup></Project>";
}
