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

    [Fact]
    public void Discover_CopyFromStage_IsIgnored()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("Api.csproj");
        var fromStage = DockerfileParser.Parse("FROM alpine:3.20\nCOPY --from=build Api.csproj ./\n");
        Assert.Same(DotnetContext.Empty, DotnetContext.Discover(fromStage, dir.Root));

        // Same file from the build context is found, so the empty result above is due to --from alone.
        var fromContext = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Api.csproj ./\n");
        Assert.Single(DotnetContext.Discover(fromContext, dir.Root).Projects);
    }

    [Fact]
    public void Discover_WildcardSource_IsExpanded()
    {
        // Wildcard sources are expanded, not skipped: the premise "skips sources containing *" does not match the code.
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("A.csproj");
        dir.WriteLibrary("B.csproj");
        dir.Write("Notes.txt", "not a project");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY *.csproj ./\n");
        var ctx = DotnetContext.Discover(df, dir.Root);
        Assert.Equal(["A.csproj", "B.csproj"], ctx.Projects.Select(p => Path.GetFileName(p.Path)));
    }

    [Fact]
    public void Discover_MissingFile_IsIgnored()
    {
        using var dir = new TempProjectDirectory();
        var onlyMissing = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Missing.csproj ./\n");
        Assert.Same(DotnetContext.Empty, DotnetContext.Discover(onlyMissing, dir.Root));

        dir.WriteLibrary("Api.csproj");
        var mixed = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Missing.csproj Api.csproj ./\n");
        var project = Assert.Single(DotnetContext.Discover(mixed, dir.Root).Projects);
        Assert.Equal("Api.csproj", Path.GetFileName(project.Path));
    }

    [Fact]
    public void Discover_DuplicateSources_AreListedOnce()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("Api.csproj");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Api.csproj Api.csproj ./\nCOPY Api.csproj ./\n");
        var project = Assert.Single(DotnetContext.Discover(df, dir.Root).Projects);
        Assert.Equal("Api.csproj", Path.GetFileName(project.Path));
    }

    [Fact]
    public void Discover_MultipleSourcesOneDestination_ReadsAllButLast()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("A.csproj");
        dir.WriteLibrary("B.csproj");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY A.csproj B.csproj ./\n");
        var ctx = DotnetContext.Discover(df, dir.Root);
        Assert.Equal(["A.csproj", "B.csproj"], ctx.Projects.Select(p => Path.GetFileName(p.Path)));
    }

    [Fact]
    public void Discover_WebProjectBecomesPrimary_EvenWhenCopiedSecond()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("Lib.csproj");
        dir.WriteWeb("Web.csproj");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Lib.csproj Web.csproj ./\n");
        var ctx = DotnetContext.Discover(df, dir.Root);
        Assert.Equal(2, ctx.Projects.Count);
        Assert.True(ctx.Primary!.IsWeb);
        Assert.Equal("Web.csproj", Path.GetFileName(ctx.Primary.Path));
        Assert.Equal(new Version(9, 0), ctx.DotnetVersion);
    }

    [Fact]
    public void Discover_NonCsprojSource_IsIgnored()
    {
        using var dir = new TempProjectDirectory();
        // The props file holds a valid TargetFramework, so it would yield a version if it were read as a project.
        dir.Write("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY Directory.Build.props ./\n");
        Assert.Same(DotnetContext.Empty, DotnetContext.Discover(df, dir.Root));
    }

    [Fact]
    public void Discover_AddInstruction_IsAlsoScanned()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("Api.csproj");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nADD Api.csproj ./\n");
        var ctx = DotnetContext.Discover(df, dir.Root);
        Assert.Single(ctx.Projects);
        Assert.Equal(new Version(8, 0), ctx.DotnetVersion);
    }

    [Fact]
    public void Discover_JsonExecFormCopy_IsScanned()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("a/a.csproj");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY [\"a/a.csproj\", \"a/\"]\n");
        var ctx = DotnetContext.Discover(df, dir.Root);
        var project = Assert.Single(ctx.Projects);
        Assert.Equal("a.csproj", Path.GetFileName(project.Path));
    }

    [Fact]
    public void Discover_CaseInsensitiveCsprojExtension()
    {
        using var dir = new TempProjectDirectory();
        // The file name is written exactly as the Dockerfile names it; Linux file lookup is case-sensitive.
        dir.WriteLibrary("A.CSPROJ");
        var df = DockerfileParser.Parse("FROM alpine:3.20\nCOPY A.CSPROJ ./\n");
        var project = Assert.Single(DotnetContext.Discover(df, dir.Root).Projects);
        Assert.Equal("A.CSPROJ", Path.GetFileName(project.Path));
    }

    [Fact]
    public void FromProjects_KeepsGivenOrder_FirstIsPrimary()
    {
        using var dir = new TempProjectDirectory();
        dir.WriteLibrary("Lib.csproj");
        dir.WriteWeb("Web.csproj");
        var ctx = DotnetContext.FromProjects([Path.Combine(dir.Root, "Lib.csproj"), Path.Combine(dir.Root, "Web.csproj")]);
        Assert.Equal(2, ctx.Projects.Count);
        Assert.Equal("Lib.csproj", Path.GetFileName(ctx.Primary!.Path));
        Assert.False(ctx.Primary.IsWeb);
        Assert.Equal(new Version(8, 0), ctx.DotnetVersion);
    }

    [Fact]
    public void Empty_HasNoVersionAndNotSelfContained()
    {
        Assert.Empty(DotnetContext.Empty.Projects);
        Assert.Null(DotnetContext.Empty.Primary);
        Assert.Null(DotnetContext.Empty.DotnetVersion);
        Assert.Empty(DotnetContext.Empty.DotnetVersions);
        Assert.False(DotnetContext.Empty.SelfContained);
    }

    /// <summary>A temporary build context that is deleted on Dispose.</summary>
    private sealed class TempProjectDirectory : IDisposable
    {
        private const string LibraryProject = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";
        private const string WebProject = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>";

        public TempProjectDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "dnl-ctx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void WriteLibrary(string relativePath) => Write(relativePath, LibraryProject);

        public void WriteWeb(string relativePath) => Write(relativePath, WebProject);

        public void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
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
