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

    [Theory]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0", true, false, true)]
    [InlineData("mcr.microsoft.com/dotnet/nightly/sdk:10.0-preview", true, false, true)]
    [InlineData("mcr.microsoft.com/dotnet/framework/aspnet:4.8", false, true, false)]
    [InlineData("mcr.microsoft.com/dotnet/monitor:8", true, false, false)]
    [InlineData("mcr.microsoft.com/powershell:7.4", false, false, false)]
    [InlineData("docker.io/library/dotnet/aspnet:8.0", false, false, false)]
    public void Classification_DotnetFamilies(string image, bool isDotnet, bool isDotnetFramework, bool isDotnetAppImage)
    {
        var reference = ImageReference.Parse(image);
        Assert.Equal(isDotnet, reference.IsDotnet);
        Assert.Equal(isDotnetFramework, reference.IsDotnetFramework);
        Assert.Equal(isDotnetAppImage, reference.IsDotnetAppImage);
    }

    [Fact]
    public void Parse_ComposedReference_RoundTrips()
    {
        var random = new Random(20240501);
        for (var i = 0; i < 2000; i++)
        {
            var parts = NextParts(random);
            var raw = parts.Compose();
            var image = ImageReference.Parse(raw);
            AssertComponents(parts, image, raw, i);
            AssertField(raw, image.Raw, "Raw", raw, i);
            AssertField(parts.Repository.Split('/')[^1], image.Flavor, "Flavor", raw, i);
        }
    }

    [Fact]
    public void Parse_SurroundingWhitespace_IsIgnored()
    {
        var random = new Random(20240501);
        for (var i = 0; i < 200; i++)
        {
            var parts = NextParts(random);
            var raw = parts.Compose();
            var image = ImageReference.Parse("  " + raw + "  ");
            AssertComponents(parts, image, raw, i);
        }
    }

    [Theory]
    [InlineData("repo:", null, "repo", null, null)]
    [InlineData("repo@", null, "repo", null, null)]
    [InlineData("", null, "", null, null)]
    [InlineData("localhost/app", "localhost", "app", null, null)]
    [InlineData("registry:5000/app", "registry:5000", "app", null, null)]
    [InlineData("user/app:1", null, "user/app", "1", null)]
    [InlineData("a.b/c/d/e:1.2.3@sha256:ff", "a.b", "c/d/e", "1.2.3", "sha256:ff")]
    [InlineData("MCR.MICROSOFT.COM/dotnet/SDK:8.0", "MCR.MICROSOFT.COM", "dotnet/SDK", "8.0", null)]
    public void Parse_EdgeCases(string raw, string? registry, string repository, string? tag, string? digest)
    {
        var image = ImageReference.Parse(raw);
        Assert.Equal(registry, image.Registry);
        Assert.Equal(repository, image.Repository);
        Assert.Equal(tag, image.Tag);
        Assert.Equal(digest, image.Digest);
    }

    [Fact]
    public void Classification_UppercaseMicrosoftRegistry_IsDotnetSdk()
    {
        var image = ImageReference.Parse("MCR.MICROSOFT.COM/dotnet/SDK:8.0");
        Assert.True(image.IsDotnet);
        Assert.Equal("sdk", image.Flavor);
    }

    [Theory]
    [InlineData("8.0", "8.0")]
    [InlineData("8.0.11-noble", "8.0")]
    [InlineData("10.0-preview", "10.0")]
    [InlineData("latest", null)]
    [InlineData("noble", null)]
    [InlineData(null, null)]
    public void TagVersion_Forms(string? tag, string? expected)
    {
        var raw = tag is null ? "mcr.microsoft.com/dotnet/sdk" : "mcr.microsoft.com/dotnet/sdk:" + tag;
        var image = ImageReference.Parse(raw);
        Assert.Equal(expected is null ? null : Version.Parse(expected), image.TagVersion);
    }

    [Fact]
    public void Parse_RandomGarbage_NeverThrows()
    {
        const string alphabet = "a/:@.$-{} ";
        var random = new Random(20240501);
        for (var i = 0; i < 2000; i++)
        {
            var chars = new char[random.Next(0, 41)];
            for (var j = 0; j < chars.Length; j++)
            {
                chars[j] = alphabet[random.Next(alphabet.Length)];
            }

            var raw = new string(chars);
            var image = ImageReference.Parse(raw);
            Assert.True(image.Repository is not null, $"Iteration {i}, '{raw}': Repository is null.");
            _ = image.Flavor;
            _ = image.TagVersion;
            _ = image.IsChiseled;
            _ = image.HasUnresolvedVariables;
            _ = image.IsDotnetAppImage;
        }
    }

    private const string Alnum = "abcdefghijklmnopqrstuvwxyz0123456789";
    private const string SegmentMiddle = "abcdefghijklmnopqrstuvwxyz0123456789_.-";
    private const string TagFirst = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_";
    private const string TagRest = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.-";
    private const string Hex = "0123456789abcdef";

    private static readonly string[] Registries =
    {
        "mcr.microsoft.com", "ghcr.io", "localhost", "localhost:5000", "registry.example.com:8443", "10.0.0.1:5000",
    };

    private sealed record ReferenceParts(string? Registry, string Repository, string? Tag, string? Digest)
    {
        public string Compose() =>
            (Registry is null ? string.Empty : Registry + "/")
            + Repository
            + (Tag is null ? string.Empty : ":" + Tag)
            + (Digest is null ? string.Empty : "@" + Digest);
    }

    private static ReferenceParts NextParts(Random random)
    {
        var registry = random.Next(2) == 0 ? null : Registries[random.Next(Registries.Length)];

        var segments = new string[random.Next(1, 5)];
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = NextSegment(random);
        }

        // Without a registry, a leading segment containing '.' or equal to 'localhost' would parse as a registry.
        while (registry is null && (segments[0].Contains('.') || segments[0] == "localhost"))
        {
            segments[0] = NextSegment(random);
        }

        string? tag = null;
        if (random.Next(2) == 0)
        {
            var chars = new char[random.Next(1, 22)];
            chars[0] = TagFirst[random.Next(TagFirst.Length)];
            for (var i = 1; i < chars.Length; i++)
            {
                chars[i] = TagRest[random.Next(TagRest.Length)];
            }

            tag = new string(chars);
        }

        string? digest = null;
        if (random.Next(2) == 0)
        {
            var chars = new char[64];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = Hex[random.Next(Hex.Length)];
            }

            digest = "sha256:" + new string(chars);
        }

        return new ReferenceParts(registry, string.Join('/', segments), tag, digest);
    }

    private static string NextSegment(Random random)
    {
        var chars = new char[random.Next(1, 9)];
        for (var i = 0; i < chars.Length; i++)
        {
            var alphabet = i == 0 || i == chars.Length - 1 ? Alnum : SegmentMiddle;
            chars[i] = alphabet[random.Next(alphabet.Length)];
        }

        return new string(chars);
    }

    private static void AssertComponents(ReferenceParts expected, ImageReference actual, string raw, int index)
    {
        AssertField(expected.Registry, actual.Registry, "Registry", raw, index);
        AssertField(expected.Repository, actual.Repository, "Repository", raw, index);
        AssertField(expected.Tag, actual.Tag, "Tag", raw, index);
        AssertField(expected.Digest, actual.Digest, "Digest", raw, index);
    }

    private static void AssertField(string? expected, string? actual, string field, string raw, int index)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            Assert.Fail($"Iteration {index}, '{raw}': {field} expected '{expected}' but was '{actual}'.");
        }
    }
}
