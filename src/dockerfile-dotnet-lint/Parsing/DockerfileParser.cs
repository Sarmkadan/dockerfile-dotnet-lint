using System.Text;
using System.Text.RegularExpressions;

namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// Parses Dockerfile text into instructions and stages. Handles parser directives
/// (<c># escape=</c>), line continuations, comments inside continuations,
/// multi-stage <c>FROM ... AS name</c> and ARG scoping rules.
/// </summary>
public static partial class DockerfileParser
{
    /// <summary>Reads and parses a Dockerfile from disk.</summary>
    public static Dockerfile ParseFile(string path) => Parse(File.ReadAllText(path), path);

    /// <summary>Parses Dockerfile text.</summary>
    public static Dockerfile Parse(string text, string path = "Dockerfile")
    {
        ArgumentNullException.ThrowIfNull(text);
        var errors = new List<ParseError>();
        var instructions = ReadInstructions(text, errors);
        var globalArgs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var stages = new List<Stage>();
        Stage? current = null;

        foreach (var instruction in instructions)
        {
            if (instruction.Keyword == "FROM")
            {
                current = CreateStage(instruction, stages, globalArgs, errors);
                stages.Add(current);
                continue;
            }

            if (current is null)
            {
                if (instruction.Keyword == "ARG")
                {
                    foreach (var (name, value) in ParseArg(instruction.Arguments))
                    {
                        globalArgs[name] = value is null ? null : Substitute(value, globalArgs);
                    }
                }
                else
                {
                    errors.Add(new ParseError(instruction.Line, $"{instruction.Keyword} before the first FROM is not allowed."));
                }

                continue;
            }

            current.Instructions.Add(instruction);
            ApplyScope(current, instruction, globalArgs);
        }

        return new Dockerfile(path, instructions, stages, globalArgs, errors);
    }

    private static void ApplyScope(Stage stage, Instruction instruction, Dictionary<string, string?> globalArgs)
    {
        if (instruction.Keyword == "ARG")
        {
            foreach (var (name, value) in ParseArg(instruction.Arguments))
            {
                // A bare ARG re-declares a global ARG and inherits its default.
                stage.Args[name] = value is not null
                    ? Substitute(value, Scope(stage))
                    : globalArgs.GetValueOrDefault(name);
            }
        }
        else if (instruction.Keyword == "ENV")
        {
            foreach (var (name, value) in ParseEnv(instruction.Arguments))
            {
                stage.Env[name] = Substitute(value, Scope(stage));
            }
        }
    }

    private static Dictionary<string, string?> Scope(Stage stage)
    {
        var scope = new Dictionary<string, string?>(stage.Args, StringComparer.Ordinal);
        foreach (var (k, v) in stage.Env)
        {
            scope[k] = v;
        }

        return scope;
    }

    private static Stage CreateStage(Instruction from, List<Stage> stages, Dictionary<string, string?> globalArgs, List<ParseError> errors)
    {
        var tokens = from.PositionalTokens;
        if (tokens.Count == 0)
        {
            errors.Add(new ParseError(from.Line, "FROM requires an image."));
            tokens = ["scratch"];
        }

        string? name = null;
        if (tokens.Count >= 3 && string.Equals(tokens[1], "AS", StringComparison.OrdinalIgnoreCase))
        {
            name = tokens[2];
        }
        else if (tokens.Count > 1)
        {
            errors.Add(new ParseError(from.Line, "Unexpected tokens after FROM image; expected 'AS name'."));
        }

        // Only global ARGs are visible in FROM.
        var baseImage = Substitute(tokens[0], globalArgs);
        var parent = stages.LastOrDefault(s => string.Equals(s.Name, baseImage, StringComparison.OrdinalIgnoreCase));
        var image = parent?.Image ?? ImageReference.Parse(baseImage);
        var stage = new Stage(stages.Count, from, baseImage, image, name, parent);
        if (parent is not null)
        {
            foreach (var (k, v) in parent.Env)
            {
                stage.Env[k] = v;
            }
        }

        return stage;
    }

    /// <summary>Splits text into logical instructions.</summary>
    internal static List<Instruction> ReadInstructions(string text, List<ParseError> errors)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var escape = '\\';
        var result = new List<Instruction>();
        var inDirectives = true;
        var buffer = new StringBuilder();
        var startLine = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (inDirectives)
            {
                var directive = DirectiveRegex().Match(trimmed);
                if (directive.Success)
                {
                    if (string.Equals(directive.Groups[1].Value, "escape", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = directive.Groups[2].Value.Trim();
                        if (value is "`" or "\\")
                        {
                            escape = value[0];
                        }
                        else
                        {
                            errors.Add(new ParseError(i + 1, $"Invalid escape directive '{value}'."));
                        }
                    }

                    continue;
                }

                inDirectives = false;
            }

            if (buffer.Length == 0)
            {
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                {
                    continue;
                }

                startLine = i + 1;
            }
            else if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                // Empty lines and comments inside a continuation are skipped by Docker.
                continue;
            }

            var content = line.TrimEnd();
            if (content.Length > 0 && content[^1] == escape)
            {
                buffer.Append(content, 0, content.Length - 1).Append(' ');
                continue;
            }

            buffer.Append(content);
            result.Add(Build(buffer.ToString(), startLine, i + 1));
            buffer.Clear();
        }

        if (buffer.Length > 0)
        {
            errors.Add(new ParseError(startLine, "File ends inside a line continuation."));
            result.Add(Build(buffer.ToString(), startLine, lines.Length));
        }

        return result;
    }

    private static Instruction Build(string logical, int start, int end)
    {
        var text = WhitespaceRegex().Replace(logical.Trim(), " ");
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        var keyword = (space < 0 ? text : text[..space]).ToUpperInvariant();
        var args = space < 0 ? string.Empty : text[(space + 1)..];
        return new Instruction(keyword, args, start, end);
    }

    /// <summary>Parses <c>ARG name[=default] [name2[=default]]</c>.</summary>
    internal static IEnumerable<(string Name, string? Value)> ParseArg(string arguments)
    {
        foreach (var token in Tokenizer.Split(arguments))
        {
            var eq = token.IndexOf('=', StringComparison.Ordinal);
            yield return eq < 0 ? (token, null) : (token[..eq], token[(eq + 1)..]);
        }
    }

    /// <summary>Parses both <c>ENV a=b c=d</c> and the legacy <c>ENV key value</c> forms.</summary>
    internal static IEnumerable<(string Name, string Value)> ParseEnv(string arguments)
    {
        var tokens = Tokenizer.Split(arguments);
        if (tokens.Count == 0)
        {
            yield break;
        }

        if (!tokens[0].Contains('=', StringComparison.Ordinal))
        {
            var trimmed = arguments.Trim();
            var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
            yield return (tokens[0], space < 0 ? string.Empty : string.Join(' ', Tokenizer.Split(trimmed[(space + 1)..])));
            yield break;
        }

        foreach (var token in tokens)
        {
            var eq = token.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                yield return (token[..eq], token[(eq + 1)..]);
            }
        }
    }

    /// <summary>Expands <c>$VAR</c>, <c>${VAR}</c>, <c>${VAR:-default}</c> and <c>${VAR:+alt}</c>. Unknown variables are kept verbatim.</summary>
    public static string Substitute(string value, IReadOnlyDictionary<string, string?> scope)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(scope);
        return VariableRegex().Replace(value, m =>
        {
            var name = m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["n"].Value;
            var op = m.Groups["op"].Value;
            var word = m.Groups["w"].Value;
            var has = scope.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v);
            return op switch
            {
                ":-" => has ? v! : word,
                ":+" => has ? word : string.Empty,
                _ => has ? v! : m.Value,
            };
        });
    }

    [GeneratedRegex(@"^#\s*([a-zA-Z]+)\s*=\s*(.*)$")]
    private static partial Regex DirectiveRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\$\{(?<b>[A-Za-z_][A-Za-z0-9_]*)(?:(?<op>:[-+])(?<w>[^}]*))?\}|\$(?<n>[A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex VariableRegex();
}
