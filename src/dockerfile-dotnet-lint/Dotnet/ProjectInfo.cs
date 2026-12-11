using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DockerfileDotnetLint.Dotnet;

/// <summary>
/// Facts read from a single SDK-style project file.
/// </summary>
public sealed partial record ProjectInfo(
    string Path,
    IReadOnlyList<string> TargetFrameworks,
    bool SelfContained,
    bool PublishAot,
    bool IsWeb,
    string? RuntimeIdentifier)
{
    /// <summary>Gets the .NET version of the first <c>netX.Y</c> or <c>netcoreappX.Y</c> target framework, if any.</summary>
    public Version? DotnetVersion => TargetFrameworks.Select(ParseTfm).FirstOrDefault(v => v is not null);

    /// <summary>Gets the distinct .NET versions of all <c>netX.Y</c> and <c>netcoreappX.Y</c> target frameworks in ascending order; empty when none.</summary>
    public IReadOnlyList<Version> DotnetVersions =>
        TargetFrameworks.Select(ParseTfm).OfType<Version>().Distinct().Order().ToList();

    /// <summary>Loads a project file from disk.</summary>
    public static ProjectInfo Load(string path) => Parse(File.ReadAllText(path), path);

    /// <summary>Parses project XML. Conditional properties are read as if their condition held.</summary>
    public static ProjectInfo Parse(string xml, string path)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new InvalidDataException($"Project file '{path}' has no root element.");

        string? Prop(string name) => root.Descendants()
            .Where(e => e.Name.LocalName == name && e.Parent?.Name.LocalName == "PropertyGroup")
            .Select(e => e.Value.Trim())
            .LastOrDefault(v => v.Length > 0);

        bool Flag(string name) => string.Equals(Prop(name), "true", StringComparison.OrdinalIgnoreCase);

        var tfms = (Prop("TargetFrameworks") ?? Prop("TargetFramework") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var sdk = root.Attribute("Sdk")?.Value ?? string.Empty;
        var isWeb = sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase)
            || root.Descendants().Any(e => e.Name.LocalName == "FrameworkReference"
                && string.Equals(e.Attribute("Include")?.Value, "Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase));

        var aot = Flag("PublishAot");
        return new ProjectInfo(path, tfms, Flag("SelfContained") || aot, aot, isWeb, Prop("RuntimeIdentifier"));
    }

    private static Version? ParseTfm(string tfm)
    {
        var m = TfmRegex().Match(tfm);
        return m.Success
            ? new Version(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;
    }

    [GeneratedRegex(@"^net(?:coreapp)?(\d+)\.(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex TfmRegex();
}
