using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DockerfileDotnetLint.Parsing;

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
    /// <summary>Maximum project file size read by <see cref="Load"/>: 2 MiB.</summary>
    private const long MaxProjectBytes = 2 * 1024 * 1024;

    /// <summary>Gets the .NET version of the first <c>netX.Y</c> or <c>netcoreappX.Y</c> target framework, if any.</summary>
    public Version? DotnetVersion => TargetFrameworks.Select(ParseTfm).FirstOrDefault(v => v is not null);

    /// <summary>Gets the distinct .NET versions of all <c>netX.Y</c> and <c>netcoreappX.Y</c> target frameworks in ascending order; empty when none.</summary>
    public IReadOnlyList<Version> DotnetVersions =>
        TargetFrameworks.Select(ParseTfm).OfType<Version>().Distinct().Order().ToList();

    /// <summary>Loads a project file from disk.</summary>
    /// <exception cref="InvalidDataException">The file is larger than 2 MiB; it is not read.</exception>
    /// <exception cref="XmlException">The XML is malformed or contains a DTD.</exception>
    public static ProjectInfo Load(string path) => Parse(BoundedFile.ReadAllText(path, MaxProjectBytes), path);

    /// <summary>
    /// Parses project XML. Properties whose element or parent <c>PropertyGroup</c> is conditioned on a Debug-only
    /// configuration (<c>$(Configuration)=='Debug'</c> or <c>!='Release'</c>) are ignored, because the image builds Release.
    /// Other conditional properties are read as if their condition held.
    /// </summary>
    /// <exception cref="XmlException">The XML is malformed or contains a DTD declaration, which is rejected rather than expanded.</exception>
    public static ProjectInfo Parse(string xml, string path)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        var doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new InvalidDataException($"Project file '{path}' has no root element.");

        string? Prop(string name) => root.Descendants()
            .Where(e => e.Name.LocalName == name && e.Parent?.Name.LocalName == "PropertyGroup" && AppliesToRelease(e))
            .Select(e => e.Value.Trim())
            .LastOrDefault(v => v.Length > 0);

        bool Flag(string name) => string.Equals(Prop(name), "true", StringComparison.OrdinalIgnoreCase);

        var tfms = (Prop("TargetFrameworks") ?? Prop("TargetFramework") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        IEnumerable<string> SdkNames()
        {
            var sources = new List<string?> { root.Attribute("Sdk")?.Value };
            sources.AddRange(root.Descendants().Where(e => e.Name.LocalName == "Sdk").Select(e => e.Attribute("Name")?.Value));
            sources.AddRange(root.Descendants().Where(e => e.Name.LocalName == "Import").Select(e => e.Attribute("Sdk")?.Value));
            return sources
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .SelectMany(s => s!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(s => s.Split('/', 2)[0].Trim());
        }

        var isWeb = SdkNames().Any(n => string.Equals(n, "Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase))
            || root.Descendants().Any(e => e.Name.LocalName == "FrameworkReference"
                && string.Equals(e.Attribute("Include")?.Value, "Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase));

        var aot = Flag("PublishAot");
        return new ProjectInfo(path, tfms, Flag("SelfContained") || aot, aot, isWeb, Prop("RuntimeIdentifier"));
    }

    private static bool AppliesToRelease(XElement e) =>
        !IsDebugOnly(e.Attribute("Condition")?.Value) && !IsDebugOnly(e.Parent?.Attribute("Condition")?.Value);

    private static bool IsDebugOnly(string? condition)
    {
        if (condition is null)
        {
            return false;
        }

        var normalized = new string(condition.Where(c => !char.IsWhiteSpace(c) && c is not ('\'' or '"')).ToArray());
        return string.Equals(normalized, "$(Configuration)==Debug", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "$(Configuration)!=Release", StringComparison.OrdinalIgnoreCase);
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
