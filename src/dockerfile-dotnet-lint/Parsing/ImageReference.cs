using System.Text.RegularExpressions;

namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// A parsed container image reference: <c>registry/repository:tag@digest</c>.
/// </summary>
public sealed partial record ImageReference(string Raw, string? Registry, string Repository, string? Tag, string? Digest)
{
    /// <summary>Gets a value indicating whether the image comes from mcr.microsoft.com.</summary>
    public bool IsMicrosoft => string.Equals(Registry, "mcr.microsoft.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether this is a modern .NET image (mcr dotnet/*, excluding .NET Framework).</summary>
    public bool IsDotnet => IsMicrosoft && Repository.StartsWith("dotnet/", StringComparison.OrdinalIgnoreCase) && !IsDotnetFramework;

    /// <summary>Gets a value indicating whether this is a Windows .NET Framework image (mcr dotnet/framework/*).</summary>
    public bool IsDotnetFramework => IsMicrosoft && Repository.StartsWith("dotnet/framework/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether this is a modern .NET SDK, ASP.NET Core, runtime or runtime-deps image, including nightly builds.</summary>
    public bool IsDotnetAppImage => IsDotnet && Flavor is "sdk" or "aspnet" or "runtime" or "runtime-deps";

    /// <summary>Gets the last path segment of the repository, for example <c>sdk</c> or <c>aspnet</c>.</summary>
    public string Flavor => Repository[(Repository.LastIndexOf('/') + 1)..].ToLowerInvariant();

    /// <summary>Gets a value indicating whether the reference still contains unresolved variables.</summary>
    public bool HasUnresolvedVariables => Raw.Contains('$', StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether the tag denotes a chiseled or distroless variant.</summary>
    public bool IsChiseled =>
        Tag is not null && (Tag.Contains("chiseled", StringComparison.OrdinalIgnoreCase)
            || Tag.Contains("distroless", StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets the major.minor version at the start of the tag (for example <c>8.0</c>), if any.</summary>
    public Version? TagVersion
    {
        get
        {
            if (Tag is null)
            {
                return null;
            }

            var match = TagVersionRegex().Match(Tag);
            return match.Success ? new Version(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;
        }
    }

    /// <summary>Parses an image reference.</summary>
    public static ImageReference Parse(string raw)
    {
        var rest = raw.Trim();
        string? digest = null;
        var at = rest.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            digest = rest[(at + 1)..];
            rest = rest[..at];
        }

        string? tag = null;
        var lastSlash = rest.LastIndexOf('/');
        var colon = rest.LastIndexOf(':');
        if (colon > lastSlash)
        {
            tag = rest[(colon + 1)..];
            rest = rest[..colon];
        }

        string? registry = null;
        var firstSlash = rest.IndexOf('/', StringComparison.Ordinal);
        if (firstSlash > 0)
        {
            var head = rest[..firstSlash];
            if (head.Contains('.', StringComparison.Ordinal) || head.Contains(':', StringComparison.Ordinal) || head == "localhost")
            {
                registry = head;
                rest = rest[(firstSlash + 1)..];
            }
        }

        return new ImageReference(raw, registry, rest, string.IsNullOrEmpty(tag) ? null : tag, string.IsNullOrEmpty(digest) ? null : digest);
    }

    [GeneratedRegex(@"^(\d+)\.(\d+)")]
    private static partial Regex TagVersionRegex();
}
