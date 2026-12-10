using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class ImageReferenceTests
{
    [Theory]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0", "mcr.microsoft.com", "dotnet/aspnet", "8.0", null)]
    [InlineData("alpine", null, "alpine", null, null)]
    [InlineData("localhost:5000/team/app:1.2@sha256:abc", "localhost:5000", "team/app", "1.2", "sha256:abc")]
    [InlineData("library/ubuntu@sha256:def", null, "library/ubuntu", null, "sha256:def")]
    public void Parse_SplitsComponents(string raw, string? registry, string repo, string? tag, string? digest)
    {
        var image = ImageReference.Parse(raw);
        Assert.Equal(registry, image.Registry);
        Assert.Equal(repo, image.Repository);
        Assert.Equal(tag, image.Tag);
        Assert.Equal(digest, image.Digest);
    }

    [Fact]
    public void Properties_DetectDotnetChiseledAndVersion()
    {
        var image = ImageReference.Parse("mcr.microsoft.com/dotnet/runtime-deps:9.0-noble-chiseled-extra");
        Assert.True(image.IsDotnet);
        Assert.True(image.IsChiseled);
        Assert.Equal("runtime-deps", image.Flavor);
        Assert.Equal(new Version(9, 0), image.TagVersion);
    }
}
