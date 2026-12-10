using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Rules;

/// <summary>Diagnostic severity.</summary>
public enum Severity
{
    /// <summary>Informational suggestion.</summary>
    Info,

    /// <summary>Likely problem.</summary>
    Warning,

    /// <summary>Definite problem.</summary>
    Error,
}

/// <summary>A single finding reported by a rule.</summary>
public sealed record Diagnostic(string RuleId, Severity Severity, string Message, int Line, string? Stage);

/// <summary>Everything a rule may inspect.</summary>
public sealed record LintContext(Dockerfile Dockerfile, DotnetContext Dotnet);

/// <summary>
/// A lint rule. Implementations must be stateless so a single instance can be reused.
/// </summary>
public interface IDockerRule
{
    /// <summary>Gets the stable rule identifier, for example <c>DNL001</c>.</summary>
    string Id { get; }

    /// <summary>Gets a one-line description.</summary>
    string Title { get; }

    /// <summary>Gets the default severity.</summary>
    Severity Severity { get; }

    /// <summary>Gets a longer explanation with rationale and a fix, shown by <c>explain</c>.</summary>
    string Explanation { get; }

    /// <summary>Runs the rule.</summary>
    IEnumerable<Diagnostic> Check(LintContext context);
}

/// <summary>Convenience base class for rules.</summary>
public abstract class DockerRule : IDockerRule
{
    /// <inheritdoc />
    public abstract string Id { get; }

    /// <inheritdoc />
    public abstract string Title { get; }

    /// <inheritdoc />
    public abstract Severity Severity { get; }

    /// <inheritdoc />
    public abstract string Explanation { get; }

    /// <inheritdoc />
    public abstract IEnumerable<Diagnostic> Check(LintContext context);

    /// <summary>Creates a diagnostic with this rule's id and severity.</summary>
    protected Diagnostic Report(string message, int line, Stage? stage) =>
        new(Id, Severity, message, line, stage?.DisplayName);

    /// <summary>Returns true when the final stage looks like a .NET runtime stage worth checking.</summary>
    protected static bool IsDotnetFinal(Stage? stage) => stage is not null && stage.Image.IsDotnet;
}
