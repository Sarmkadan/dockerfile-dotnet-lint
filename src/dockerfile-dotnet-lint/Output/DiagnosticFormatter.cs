using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Output;

/// <summary>Renders diagnostics as text, JSON or SARIF 2.1.0.</summary>
public static class DiagnosticFormatter
{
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
            sb.Append(CultureInfo.InvariantCulture, $"{path}:{d.Line}: {d.Severity.ToString().ToLowerInvariant()} {d.RuleId}: {d.Message}").Append('\n');
        }

        sb.Append(diagnostics.Count == 0 ? "No problems found." : $"{diagnostics.Count} problem(s) found.").Append('\n');
        return sb.ToString();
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
        foreach (var rule in RuleRegistry.All)
        {
            rules.Add(new JsonObject
            {
                ["id"] = rule.Id,
                ["shortDescription"] = new JsonObject { ["text"] = rule.Title },
                ["fullDescription"] = new JsonObject { ["text"] = rule.Explanation },
                ["defaultConfiguration"] = new JsonObject { ["level"] = Level(rule.Severity) },
            });
        }

        var results = new JsonArray();
        foreach (var d in diagnostics)
        {
            results.Add(new JsonObject
            {
                ["ruleId"] = d.RuleId,
                ["level"] = Level(d.Severity),
                ["message"] = new JsonObject { ["text"] = d.Message },
                ["locations"] = new JsonArray(new JsonObject
                {
                    ["physicalLocation"] = new JsonObject
                    {
                        ["artifactLocation"] = new JsonObject { ["uri"] = path.Replace('\\', '/') },
                        ["region"] = new JsonObject { ["startLine"] = Math.Max(1, d.Line) },
                    },
                }),
            });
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
                        ["informationUri"] = "https://github.com/Sarmkadan/dockerfile-dotnet-lint",
                        ["rules"] = rules,
                    },
                },
                ["results"] = results,
            }),
        };
        return log.ToJsonString(Indented);
    }

    private static string Level(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };
}
