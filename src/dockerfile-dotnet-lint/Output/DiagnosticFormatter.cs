using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Output;

/// <summary>Renders diagnostics as text, JSON or SARIF 2.1.0.</summary>
public static class DiagnosticFormatter
{
    private const string ParseProblemId = "DNL000";
    private const string HelpUri = "https://github.com/Sarmkadan/dockerfile-dotnet-lint#rules";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Renders diagnostics in the requested format (<c>text</c>, <c>json</c> or <c>sarif</c>).</summary>
    public static string Format(string format, string path, IReadOnlyList<Diagnostic> diagnostics) =>
        format.ToLowerInvariant() switch
        {
            "text" => Text(path, diagnostics),
            "json" => Json(path, diagnostics),
            "sarif" => Sarif(path, diagnostics),
            _ => throw new ArgumentException($"Unknown format '{format}'. Use text, json or sarif.", nameof(format)),
        };

    /// <summary>Renders <c>path:line: severity RULE: message</c> lines with a summary.</summary>
    public static string Text(string path, IReadOnlyList<Diagnostic> diagnostics)
    {
        var sb = new StringBuilder();
        foreach (var d in diagnostics)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{Sanitize(path)}:{d.Line}: {d.Severity.ToString().ToLowerInvariant()} {d.RuleId}: {Sanitize(d.Message)}").Append('\n');
        }

        sb.Append(diagnostics.Count == 0 ? "No problems found." : $"{diagnostics.Count} problem(s) found.").Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// Replaces control characters and bidi overrides/isolates with <c>\uXXXX</c> so untrusted Dockerfile text
    /// cannot inject terminal escape sequences or visually reorder a line. Returns the input instance when nothing changes.
    /// </summary>
    private static string Sanitize(string value)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var needsEscape = char.IsControl(c) || (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩');
            if (needsEscape)
            {
                sb ??= new StringBuilder(value.Length + 16).Append(value, 0, i);
                sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? value;
    }

    /// <summary>Renders a JSON array of diagnostics.</summary>
    public static string Json(string path, IReadOnlyList<Diagnostic> diagnostics)
    {
        var array = new JsonArray();
        foreach (var d in diagnostics)
        {
            array.Add(new JsonObject
            {
                ["file"] = path,
                ["line"] = d.Line,
                ["ruleId"] = d.RuleId,
                ["severity"] = d.Severity.ToString().ToLowerInvariant(),
                ["stage"] = d.Stage,
                ["message"] = d.Message,
            });
        }

        return array.ToJsonString(Indented);
    }

    /// <summary>Renders a SARIF 2.1.0 log suitable for GitHub code scanning.</summary>
    public static string Sarif(string path, IReadOnlyList<Diagnostic> diagnostics)
    {
        var rules = new JsonArray();
        var ruleIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var rule in RuleRegistry.All)
        {
            ruleIndexes[rule.Id] = rules.Count;
            rules.Add(new JsonObject
            {
                ["id"] = rule.Id,
                ["shortDescription"] = new JsonObject { ["text"] = rule.Title },
                ["fullDescription"] = new JsonObject { ["text"] = rule.Explanation },
                ["defaultConfiguration"] = new JsonObject { ["level"] = Level(rule.Severity) },
                ["helpUri"] = HelpUri,
            });
        }

        ruleIndexes[ParseProblemId] = rules.Count;
        rules.Add(new JsonObject
        {
            ["id"] = ParseProblemId,
            ["shortDescription"] = new JsonObject { ["text"] = "Dockerfile parse problem" },
            ["defaultConfiguration"] = new JsonObject { ["level"] = "error" },
            ["helpUri"] = HelpUri,
        });

        var results = new JsonArray();
        foreach (var d in diagnostics)
        {
            var result = new JsonObject { ["ruleId"] = d.RuleId };
            if (ruleIndexes.TryGetValue(d.RuleId, out var ruleIndex))
            {
                result["ruleIndex"] = ruleIndex;
            }

            result["level"] = Level(d.Severity);
            result["message"] = new JsonObject { ["text"] = d.Message };
            result["locations"] = new JsonArray(new JsonObject
            {
                ["physicalLocation"] = new JsonObject
                {
                    ["artifactLocation"] = new JsonObject { ["uri"] = ArtifactUri(path) },
                    ["region"] = new JsonObject { ["startLine"] = Math.Max(1, d.Line) },
                },
            });
            results.Add(result);
        }

        var log = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "dockerfile-dotnet-lint",
                        ["version"] = DriverVersion(),
                        ["informationUri"] = "https://github.com/Sarmkadan/dockerfile-dotnet-lint",
                        ["rules"] = rules,
                    },
                },
                ["results"] = results,
            }),
        };
        return log.ToJsonString(Indented);
    }

    /// <summary>Returns the assembly's informational version without any <c>+commit</c> build-metadata suffix.</summary>
    private static string DriverVersion()
    {
        var informational = typeof(DiagnosticFormatter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = informational.IndexOf('+');
        return plus >= 0 ? informational[..plus] : informational;
    }

    /// <summary>Builds a SARIF artifact URI: a <c>file</c> URI for rooted paths, otherwise a percent-encoded relative reference.</summary>
    private static string ArtifactUri(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return new Uri(Path.GetFullPath(path)).AbsoluteUri;
        }

        return string.Join('/', path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
    }

    private static string Level(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };
}
