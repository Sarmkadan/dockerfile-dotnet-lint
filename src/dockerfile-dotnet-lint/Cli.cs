using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Output;
using DockerfileDotnetLint.Parsing;
using DockerfileDotnetLint.Rules;

namespace DockerfileDotnetLint;

/// <summary>Command-line entry logic, separated from <c>Main</c> for testing.</summary>
public static class Cli
{
    private const string Usage =
        "Usage:\n" +
        "  dockerfile-dotnet-lint check <Dockerfile> [--project <csproj>]... [--format text|json|sarif] [--fail-on error|warning|info]\n" +
        "  dockerfile-dotnet-lint explain <ruleId>\n" +
        "  dockerfile-dotnet-lint rules\n";

    /// <summary>Runs the CLI. Returns 0 when clean, 1 when findings reach the fail threshold, 2 on usage errors.</summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            stdout.Write(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        try
        {
            return args[0] switch
            {
                "check" => Check(args[1..], stdout, stderr),
                "explain" => Explain(args[1..], stdout, stderr),
                "rules" => ListRules(stdout),
                _ => Fail(stderr, $"Unknown command '{args[0]}'."),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException or ArgumentException)
        {
            stderr.WriteLine($"error: {ex.Message}");
            return 2;
        }
    }

    private static int Check(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? file = null;
        var format = "text";
        var failOn = Severity.Warning;
        var projects = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project" or "-p" when i + 1 < args.Length:
                    projects.Add(args[++i]);
                    break;
                case "--format" or "-f" when i + 1 < args.Length:
                    format = args[++i];
                    break;
                case "--fail-on" when i + 1 < args.Length:
                    if (!Enum.TryParse(args[++i], ignoreCase: true, out failOn))
                    {
                        return Fail(stderr, $"Invalid --fail-on value '{args[i]}'.");
                    }

                    break;
                default:
                    if (args[i].StartsWith('-') || file is not null)
                    {
                        return Fail(stderr, $"Unexpected argument '{args[i]}'.");
                    }

                    file = args[i];
                    break;
            }
        }

        if (format is not ("text" or "json" or "sarif"))
        {
            return Fail(stderr, $"Unknown format '{format}'.");
        }

        file ??= "Dockerfile";
        if (!File.Exists(file))
        {
            return Fail(stderr, $"Dockerfile '{file}' not found.");
        }

        var dockerfile = DockerfileParser.ParseFile(file);
        var dotnet = projects.Count > 0
            ? DotnetContext.FromProjects(projects)
            : DotnetContext.Discover(dockerfile, Path.GetDirectoryName(Path.GetFullPath(file)) ?? ".");
        var diagnostics = new Linter().Lint(dockerfile, dotnet);
        stdout.Write(DiagnosticFormatter.Format(format, file, diagnostics));
        if (format != "text")
        {
            stdout.WriteLine();
        }

        return diagnostics.Any(d => d.Severity >= failOn) ? 1 : 0;
    }

    private static int Explain(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 1)
        {
            return Fail(stderr, "explain expects exactly one rule id.");
        }

        var rule = RuleRegistry.Find(args[0]);
        if (rule is null)
        {
            return Fail(stderr, $"Unknown rule '{args[0]}'. Run 'dockerfile-dotnet-lint rules' to list rules.");
        }

        stdout.WriteLine($"{rule.Id}: {rule.Title}");
        stdout.WriteLine($"Severity: {rule.Severity.ToString().ToLowerInvariant()}");
        stdout.WriteLine();
        stdout.WriteLine(rule.Explanation);
        return 0;
    }

    private static int ListRules(TextWriter stdout)
    {
        foreach (var rule in RuleRegistry.All)
        {
            stdout.WriteLine($"{rule.Id}  {rule.Severity.ToString().ToLowerInvariant(),-7}  {rule.Title}");
        }

        return 0;
    }

    private static int Fail(TextWriter stderr, string message)
    {
        stderr.WriteLine($"error: {message}");
        stderr.Write(Usage);
        return 2;
    }
}
