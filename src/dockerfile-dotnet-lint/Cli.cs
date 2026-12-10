using System.Reflection;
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
        "  dockerfile-dotnet-lint check <Dockerfile> [--project <csproj>]... [--format text|json|sarif] [--fail-on error|warning|info|none]\n" +
        "  dockerfile-dotnet-lint explain <ruleId>\n" +
        "  dockerfile-dotnet-lint rules\n" +
        "  dockerfile-dotnet-lint --version | -V\n";

    /// <summary>Id of the diagnostic the parser reports; it has no rule class in <see cref="RuleRegistry"/>.</summary>
    private const string ParseProblemId = "DNL000";

    /// <summary>
    /// Runs the CLI. Returns 0 when clean, 1 when findings reach the fail threshold, 2 on usage or I/O errors,
    /// and 3 on an unexpected internal error (reported on <paramref name="stderr"/>).
    /// </summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Length == 0)
        {
            stderr.Write(Usage);
            return 2;
        }

        if (args[0] is "-h" or "--help" or "help")
        {
            stdout.Write(Usage);
            return 0;
        }

        if (args[0] is "--version" or "-V")
        {
            stdout.WriteLine($"dockerfile-dotnet-lint {VersionString()}");
            return 0;
        }

        return Guard(() => args[0] switch
        {
            "check" => Check(args[1..], stdout, stderr),
            "explain" => Explain(args[1..], stdout, stderr),
            "rules" => ListRules(stdout),
            _ => Fail(stderr, $"Unknown command '{args[0]}'."),
        }, stderr);
    }

    /// <summary>
    /// Runs <paramref name="action"/> and maps its failures to exit codes. Usage and I/O failures are written to
    /// <paramref name="stderr"/> as <c>error: message</c> and return 2. Any other exception is written as
    /// <c>internal error: Type: message</c> with a request to report it, and returns 3.
    /// </summary>
    internal static int Guard(Func<int> action, TextWriter stderr)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException or ArgumentException)
        {
            stderr.WriteLine($"error: {ex.Message}");
            return 2;
        }
#pragma warning disable CA1031 // Deliberate process boundary: any unexpected failure must become exit code 3, not an unhandled crash.
        catch (Exception ex)
        {
            stderr.WriteLine($"internal error: {ex.GetType().Name}: {ex.Message}");
            stderr.WriteLine("Please report this at https://github.com/Sarmkadan/dockerfile-dotnet-lint/issues");
            return 3;
        }
#pragma warning restore CA1031
    }

    /// <summary>Returns the assembly's informational version without any <c>+commit</c> build-metadata suffix.</summary>
    private static string VersionString()
    {
        var informational = typeof(Cli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = informational.IndexOf('+');
        return plus >= 0 ? informational[..plus] : informational;
    }

    private static int Check(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? file = null;
        var format = "text";
        Severity? failOn = Severity.Warning;
        var projects = new List<string>();
        var tokens = ExpandEqualsForm(args);
        var endOfOptions = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var arg = tokens[i];
            if (!endOfOptions && arg == "--")
            {
                endOfOptions = true;
                continue;
            }

            if (!endOfOptions && arg is "-h" or "--help")
            {
                stdout.Write(Usage);
                return 0;
            }

            switch (endOfOptions ? null : arg)
            {
                case "--project" or "-p":
                {
                    var value = NextValue(tokens, ref i);
                    if (value is null)
                    {
                        return Fail(stderr, $"Option '{arg}' requires a value.");
                    }

                    projects.Add(value);
                    break;
                }
                case "--format" or "-f":
                {
                    var value = NextValue(tokens, ref i);
                    if (value is null)
                    {
                        return Fail(stderr, $"Option '{arg}' requires a value.");
                    }

                    format = value.ToLowerInvariant();
                    break;
                }
                case "--fail-on":
                {
                    var value = NextValue(tokens, ref i);
                    if (value is null)
                    {
                        return Fail(stderr, $"Option '{arg}' requires a value.");
                    }

                    switch (value.ToLowerInvariant())
                    {
                        case "error":
                            failOn = Severity.Error;
                            break;
                        case "warning":
                            failOn = Severity.Warning;
                            break;
                        case "info":
                            failOn = Severity.Info;
                            break;
                        case "none":
                            failOn = null;
                            break;
                        default:
                            return Fail(stderr, $"Invalid --fail-on value '{value}'.");
                    }

                    break;
                }
                default:
                    if (!endOfOptions && arg.StartsWith('-') || file is not null)
                    {
                        return Fail(stderr, $"Unexpected argument '{arg}'.");
                    }

                    file = arg;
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

        return failOn is { } threshold && diagnostics.Any(d => d.Severity >= threshold) ? 1 : 0;
    }

    /// <summary>Splits <c>--name=value</c> arguments into two elements; arguments after <c>--</c> are left untouched.</summary>
    private static List<string> ExpandEqualsForm(string[] args)
    {
        var tokens = new List<string>(args.Length);
        var endOfOptions = false;
        foreach (var arg in args)
        {
            if (arg == "--")
            {
                endOfOptions = true;
            }

            var eq = arg.IndexOf('=');
            if (!endOfOptions && arg.StartsWith("--", StringComparison.Ordinal) && eq > 2)
            {
                tokens.Add(arg[..eq]);
                tokens.Add(arg[(eq + 1)..]);
            }
            else
            {
                tokens.Add(arg);
            }
        }

        return tokens;
    }

    /// <summary>Returns the argument after <paramref name="index"/> and advances <paramref name="index"/> to it, or null when there is none.</summary>
    private static string? NextValue(List<string> tokens, ref int index)
    {
        if (index + 1 >= tokens.Count)
        {
            return null;
        }

        return tokens[++index];
    }

    private static int Explain(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 1)
        {
            return Fail(stderr, "explain expects exactly one rule id.");
        }

        var id = NormalizeRuleId(args[0]);
        if (id == ParseProblemId)
        {
            stdout.WriteLine($"{ParseProblemId}: Dockerfile parse problem");
            stdout.WriteLine("Severity: error");
            stdout.WriteLine();
            stdout.WriteLine(
                "Reported when the Dockerfile cannot be parsed: instructions before the first FROM, FROM without an " +
                "image, unexpected tokens after the image, an invalid escape directive, or a file that ends inside a " +
                "line continuation. These diagnostics come from the parser, not from a rule, and cannot be disabled " +
                "because the other rules depend on a well-formed Dockerfile.");
            return 0;
        }

        var rule = RuleRegistry.Find(id);
        if (rule is null)
        {
            var last = RuleRegistry.All[^1].Id;
            return Fail(stderr, $"Unknown rule '{args[0]}'. Known rules: {ParseProblemId}-{last}. Run 'dockerfile-dotnet-lint rules' to list rules.");
        }

        stdout.WriteLine($"{rule.Id}: {rule.Title}");
        stdout.WriteLine($"Severity: {rule.Severity.ToString().ToLowerInvariant()}");
        stdout.WriteLine();
        stdout.WriteLine(rule.Explanation);
        return 0;
    }

    /// <summary>
    /// Accepts <c>DNL003</c>, <c>dnl3</c>, <c>3</c> or <c>" dnl003 "</c> and returns the canonical <c>DNLnnn</c> form.
    /// Input without one to three digits after an optional <c>DNL</c> prefix is returned unchanged.
    /// </summary>
    private static string NormalizeRuleId(string id)
    {
        var trimmed = id.Trim();
        var digits = trimmed.StartsWith("DNL", StringComparison.OrdinalIgnoreCase) ? trimmed[3..] : trimmed;
        if (digits.Length is >= 1 and <= 3 && digits.All(c => c is >= '0' and <= '9'))
        {
            return "DNL" + digits.PadLeft(3, '0');
        }

        return id;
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
