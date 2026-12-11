using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint.Tests;

public class LinterTests
{
    [Fact]
    public void Lint_SortsByLineThenRuleId()
    {
        var linter = new Linter([
            new StubRule("B", (5, "b5"), (1, "b1")),
            new StubRule("A", (5, "a5")),
        ]);

        var result = linter.Lint(DockerfileParser.Parse("FROM alpine:3.20\n"));

        Assert.Equal([(1, "B"), (5, "A"), (5, "B")], result.Select(d => (d.Line, d.RuleId)).ToList());
    }

    [Fact]
    public void Lint_CustomRuleList_ReplacesBuiltIns()
    {
        var linter = new Linter([]);

        var result = linter.Lint(DockerfileParser.Parse("FROM mcr.microsoft.com/dotnet/sdk:latest\n"));

        Assert.Empty(result);
    }

    [Fact]
    public void Lint_ParseErrors_BecomeDnl000Errors()
    {
        var linter = new Linter([]);

        var result = linter.Lint(DockerfileParser.Parse("RUN echo hi\nFROM alpine:3.20\n"));

        var diagnostic = Assert.Single(result);
        Assert.Equal("DNL000", diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Line);
        Assert.Null(diagnostic.Stage);
    }

    [Fact]
    public void Lint_NullDockerfile_Throws()
    {
        var linter = new Linter([]);

        Assert.Throws<ArgumentNullException>(() => linter.Lint(null!));
    }

    [Fact]
    public void Lint_NullDotnetContext_UsesEmpty()
    {
        DotnetContext? seen = null;
        var linter = new Linter([new StubRule("CTX", context => seen = context.Dotnet)]);

        linter.Lint(DockerfileParser.Parse("FROM alpine:3.20\n"), null);

        Assert.Same(DotnetContext.Empty, seen);
    }

    [Fact]
    public void Lint_EmptyDockerfile_HasNoDiagnostics()
    {
        var result = new Linter().Lint(DockerfileParser.Parse(""));

        Assert.Empty(result);
    }

    private sealed class StubRule : IDockerRule
    {
        private readonly Action<LintContext>? _capture;
        private readonly (int Line, string Message)[] _hits;

        public StubRule(string id, params (int Line, string Message)[] hits)
        {
            Id = id;
            _hits = hits;
        }

        public StubRule(string id, Action<LintContext> capture)
        {
            Id = id;
            _capture = capture;
            _hits = [];
        }

        public string Id { get; }

        public string Title => Id;

        public Severity Severity => Severity.Info;

        public string Explanation => Id;

        public IEnumerable<Diagnostic> Check(LintContext context)
        {
            _capture?.Invoke(context);
            return _hits.Select(h => new Diagnostic(Id, Severity.Info, h.Message, h.Line, null));
        }
    }
}
