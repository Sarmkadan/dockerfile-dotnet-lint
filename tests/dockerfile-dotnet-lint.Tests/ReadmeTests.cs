using System.Text.RegularExpressions;
using DockerfileDotnetLint.Rules;
using static DockerfileDotnetLint.Tests.TestUtil;

namespace DockerfileDotnetLint.Tests;

public class ReadmeTests
{
    private static readonly Regex RuleRow = new(
        @"^\|\s*(DNL\d{3})\s*\|\s*(error|warning|info)\s*\|\s*(.+?)\s*\|\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static string Readme() => File.ReadAllText(Path.Combine(RepoRoot(), "README.md"));

    private static List<(string Id, string Severity)> TableRows() =>
        RuleRow.Matches(Readme()).Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();

    [Fact]
    public void Readme_RuleTable_ListsExactlyTheRegisteredRules()
    {
        var documented = TableRows().Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var registered = Rules.RuleRegistry.All.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        var missing = registered.Except(documented).OrderBy(id => id, StringComparer.Ordinal).ToList();
        var extra = documented.Except(registered).OrderBy(id => id, StringComparer.Ordinal).ToList();

        Assert.True(
            missing.Count == 0 && extra.Count == 0,
            $"README rule table is out of sync with RuleRegistry. " +
            $"Registered but not in README: [{string.Join(", ", missing)}]. " +
            $"In README but not registered: [{string.Join(", ", extra)}].");
    }

    [Fact]
    public void Readme_RuleTable_SeveritiesMatchDefaults()
    {
        foreach (var (id, severity) in TableRows())
        {
            var rule = Rules.RuleRegistry.Find(id);
            Assert.True(rule is not null, $"README row {id} has no registered rule.");
            Assert.Equal(rule.Severity.ToString().ToLowerInvariant(), severity);
        }
    }

    [Fact]
    public void Readme_RuleTable_IsSortedById()
    {
        var ids = TableRows().Select(r => r.Id).ToList();
        for (var i = 1; i < ids.Count; i++)
        {
            Assert.True(
                string.CompareOrdinal(ids[i - 1], ids[i]) < 0,
                $"README rule table is not strictly ascending: {ids[i - 1]} is followed by {ids[i]}.");
        }
    }

    [Fact]
    public void Readme_MentionsParseErrorId()
    {
        Assert.Contains("DNL000", Readme(), StringComparison.Ordinal);
    }

    [Fact]
    public void Readme_QuickStartCommands_Exist()
    {
        var readme = Readme();
        foreach (var cmd in new[] { "check", "explain", "rules" })
        {
            Assert.Contains($"dockerfile-dotnet-lint {cmd}", readme, StringComparison.Ordinal);
        }

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = Cli.Run(["rules"], stdout, stderr);

        Assert.Equal(0, code);
        var lines = stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var expected = Rules.RuleRegistry.All.Select(r => r.Id).ToList();
        Assert.Equal(expected.Count, lines.Length);
        Assert.Equal(expected, lines.Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]));
    }
}
