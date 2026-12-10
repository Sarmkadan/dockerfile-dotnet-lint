using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint;

/// <summary>Runs rules against a parsed Dockerfile.</summary>
public sealed class Linter
{
    private readonly IReadOnlyList<IDockerRule> _rules;

    /// <summary>Creates a linter with the given rules, or the built-in set.</summary>
    public Linter(IReadOnlyList<IDockerRule>? rules = null)
    {
        _rules = rules ?? RuleRegistry.All;
    }

    /// <summary>Lints a Dockerfile and returns diagnostics sorted by line then rule id.</summary>
    public IReadOnlyList<Diagnostic> Lint(Dockerfile dockerfile, DotnetContext? dotnet = null)
    {
        ArgumentNullException.ThrowIfNull(dockerfile);
        var context = new LintContext(dockerfile, dotnet ?? DotnetContext.Empty);
        var parseDiagnostics = dockerfile.Errors.Select(e => new Diagnostic("DNL000", Severity.Error, e.Message, e.Line, null));
        return parseDiagnostics
            .Concat(_rules.SelectMany(r => r.Check(context)))
            .OrderBy(d => d.Line)
            .ThenBy(d => d.RuleId, StringComparer.Ordinal)
            .ToList();
    }
}
