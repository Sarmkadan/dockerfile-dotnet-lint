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
    /// <summary>Maximum Dockerfile size read by <see cref="ParseFile"/>: 1 MiB.</summary>
    private const long MaxDockerfileBytes = 1024 * 1024;

    /// <summary>Reads and parses a Dockerfile from disk.</summary>
    /// <exception cref="InvalidDataException">The file is larger than 1 MiB; it is not read.</exception>
    public static Dockerfile ParseFile(string path) => Parse(BoundedFile.ReadAllText(path, MaxDockerfileBytes), path);

    private static readonly HashSet<string> KnownKeywords = new(StringComparer.Ordinal)
    {
        "ADD", "ARG", "CMD", "COPY", "ENTRYPOINT", "ENV", "EXPOSE", "FROM", "HEALTHCHECK", "LABEL",
        "MAINTAINER", "ONBUILD", "RUN", "SHELL", "STOPSIGNAL", "USER", "VOLUME", "WORKDIR",
    };

    /// <summary>Parses Dockerfile text.</summary>
    public static Dockerfile Parse(string text, string path = "Dockerfile")
    {
        ArgumentNullException.ThrowIfNull(text);
        var errors = new List<ParseError>();
        var instructions = ReadInstructions(text, errors);
        var globalArgs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var stages = new List<Stage>();
        Stage? current = null;
        var heredocSeen = false;

        foreach (var instruction in instructions)
        {
            var unknownKeyword = !KnownKeywords.Contains(instruction.Keyword) && !heredocSeen;
            heredocSeen |= IsHeredocStart(instruction);
            if (unknownKeyword)
            {
                var message = $"Unknown instruction '{instruction.Keyword}'.";
                if (instruction.Keyword.Length > 0 && !char.IsAsciiLetter(instruction.Keyword[0]))
                {
                    message += " A line continuation may be missing on the previous line.";
                }

                errors.Add(new ParseError(instruction.Line, message));
            }

            if (instruction.Keyword == "ONBUILD" && !IsValidOnbuildTrigger(instruction.Arguments))
            {
                errors.Add(new ParseError(instruction.Line, "ONBUILD requires a valid trigger instruction."));
            }

            if (instruction.Keyword == "FROM")
            {
                current = CreateStage(instruction, stages, globalArgs, errors);
                stages.Add(current);
                continue;
            }

            if (current is null)
            {
                if (unknownKeyword)
                {
                    continue;
                }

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

    private static bool IsValidOnbuildTrigger(string arguments)
    {
        var trigger = arguments.Split(' ', 2)[0].ToUpperInvariant();
        return KnownKeywords.Contains(trigger) && trigger is not ("ONBUILD" or "FROM" or "MAINTAINER");
    }

    // Heredoc bodies are still split into pseudo-instructions by ReadInstructions (heredoc support is a
    // separately queued task). Until the parser understands heredocs, the body lines after a heredoc start
    // are not instructions, so unknown keywords are not reported for the rest of the file. Delete this helper
    // and the heredocSeen guard in Parse once heredocs are parsed.
    private static bool IsHeredocStart(Instruction instruction) => HeredocStartRegex().IsMatch(instruction.Arguments);

    private static void ApplyScope(Stage stage, Instruction instruction, Dictionary<string, string?> globalArgs)
    {
        if (instruction.Keyword == "ARG")
        {
            foreach (var (name, value) in ParseArg(instruction.Arguments))
            {
                // A bare ARG re-declares a global ARG and inherits its default.
                stage.Args[name] = value is not null
                    ? Expand(value, stage)
                    : globalArgs.GetValueOrDefault(name);
            }
        }
        else if (instruction.Keyword == "ENV")
        {
            foreach (var (name, value) in ParseEnv(instruction.Arguments))
            {
                stage.Env[name] = Expand(value, stage);
            }
        }
    }

    // Building the scope copies every ARG and ENV of the stage, so it is skipped for values without '$'.
    private static string Expand(string value, Stage stage) =>
        value.Contains('$', StringComparison.Ordinal) ? Substitute(value, Scope(stage)) : value;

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
            var alias = tokens[2];
            if (!StageNameRegex().IsMatch(alias))
            {
                errors.Add(new ParseError(from.Line, $"Invalid stage name '{alias}'; it must start with a letter and contain only letters, digits, '-', '_' and '.'."));
            }
            else
            {
                var first = stages.FirstOrDefault(s => string.Equals(s.Name, alias, StringComparison.OrdinalIgnoreCase));
                if (first is not null)
                {
                    errors.Add(new ParseError(from.Line, $"Duplicate stage name '{alias}'; it was first defined on line {first.From.Line}."));
                }

                name = alias;
            }

            if (tokens.Count > 3)
            {
                errors.Add(new ParseError(from.Line, $"Unexpected tokens after stage name '{alias}'."));
            }
        }
        else if (tokens.Count == 2 && string.Equals(tokens[1], "AS", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new ParseError(from.Line, "AS requires a stage name after the FROM image."));
        }
        else if (tokens.Count > 1)
        {
            errors.Add(new ParseError(from.Line, "Unexpected tokens after FROM image; expected 'AS name'."));
        }

        // Only global ARGs are visible in FROM.
        var baseImage = Substitute(tokens[0], globalArgs);
        var parent = stages.LastOrDefault(s => string.Equals(s.Name, baseImage, StringComparison.OrdinalIgnoreCase));
        var image = parent?.Image ?? ImageReference.Parse(baseImage);
        var platform = from.GetFlag("platform") is { } platformFlag
            ? Substitute(platformFlag, globalArgs)
            : parent?.Platform;
        var stage = new Stage(stages.Count, from, baseImage, image, name, parent, platform);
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
        // A leading byte-order mark is not part of the first line's content.
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var escape = '\\';
        var result = new List<Instruction>();
        var inDirectives = true;
        var buffer = new StringBuilder();
        var startLine = 0;
        var endLine = 0;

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

            endLine = i + 1;
            var content = line.TrimEnd();
            if (content.Length > 0 && content[^1] == escape)
            {
                buffer.Append(content, 0, content.Length - 1).Append(' ');
                continue;
            }

            buffer.Append(content);
            result.Add(Build(buffer.ToString(), startLine, endLine, errors));
            buffer.Clear();
        }

        if (buffer.Length > 0)
        {
            errors.Add(new ParseError(startLine, "File ends inside a line continuation."));
            result.Add(Build(buffer.ToString(), startLine, endLine, errors));
        }

        return result;
    }

    private static Instruction Build(string logical, int start, int end, List<ParseError> errors)
    {
        var text = CollapseWhitespace(logical.Trim(), out var unterminatedQuote);
        if (unterminatedQuote)
        {
            errors.Add(new ParseError(start, "Unterminated quote; the closing quote is missing."));
        }

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        var keyword = (space < 0 ? text : text[..space]).ToUpperInvariant();
        var args = space < 0 ? string.Empty : text[(space + 1)..];
        return new Instruction(keyword, args, start, end);
    }

    /// <summary>
    /// Replaces each run of whitespace outside single or double quotes with one space. Whitespace inside
    /// quotes is kept verbatim. A <c>\"</c> inside double quotes does not close the quote, and a backslash-escaped
    /// quote outside quotes does not open one. An unterminated quote treats the rest of the text as quoted and
    /// sets <paramref name="unterminatedQuote"/>.
    /// </summary>
    private static string CollapseWhitespace(string text, out bool unterminatedQuote)
    {
        var result = new StringBuilder(text.Length);
        char? quote = null;
        var pendingSpace = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote is null && char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace)
            {
                result.Append(' ');
                pendingSpace = false;
            }

            if (quote is null)
            {
                if (c == '\\' && i + 1 < text.Length && text[i + 1] is ('"' or '\''))
                {
                    result.Append(c).Append(text[++i]);
                    continue;
                }

                if (c is '"' or '\'')
                {
                    quote = c;
                }
            }
            else if (quote == '"' && c == '\\' && i + 1 < text.Length && text[i + 1] == '"')
            {
                result.Append(c).Append(text[++i]);
                continue;
            }
            else if (c == quote)
            {
                quote = null;
            }

            result.Append(c);
        }

        unterminatedQuote = quote is not null;
        return result.ToString();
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

    /// <summary>
    /// Expands <c>$VAR</c>, <c>${VAR}</c>, <c>${VAR:-word}</c>, <c>${VAR-word}</c>, <c>${VAR:+word}</c> and
    /// <c>${VAR+word}</c>. A key with a non-null value (even an empty one) is set; a missing key or a null
    /// value (ARG without default) is unset and its plain references are kept verbatim. <c>:-</c> and <c>:+</c>
    /// treat an empty value as unset, <c>-</c> and <c>+</c> only treat a null or missing value as unset. Words
    /// are themselves substituted, and <c>\$</c> yields a literal <c>$</c>. Malformed references are copied unchanged.
    /// </summary>
    public static string Substitute(string value, IReadOnlyDictionary<string, string?> scope)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(scope);
        if (value.IndexOf('$', StringComparison.Ordinal) < 0)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        var i = 0;
        while (i < value.Length)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length && value[i + 1] == '$')
            {
                sb.Append('$');
                i += 2;
            }
            else if (c != '$' || i + 1 >= value.Length)
            {
                sb.Append(c);
                i++;
            }
            else if (value[i + 1] == '{')
            {
                i = SubstituteBraced(value, i, scope, sb);
            }
            else if (IsNameStart(value[i + 1]))
            {
                var end = NameEnd(value, i + 1);
                if (scope.TryGetValue(value[(i + 1)..end], out var v) && v is not null)
                {
                    sb.Append(v);
                }
                else
                {
                    sb.Append(value, i, end - i);
                }

                i = end;
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        return sb.ToString();
    }

    /// <summary>Expands the <c>${...}</c> form starting at <paramref name="start"/> (the <c>$</c>) and returns the index after it.</summary>
    private static int SubstituteBraced(string value, int start, IReadOnlyDictionary<string, string?> scope, StringBuilder sb)
    {
        var nameStart = start + 2;
        if (nameStart >= value.Length || !IsNameStart(value[nameStart]))
        {
            sb.Append('$');
            return start + 1;
        }

        var nameEnd = NameEnd(value, nameStart);
        var name = value[nameStart..nameEnd];
        if (nameEnd >= value.Length)
        {
            sb.Append('$');
            return start + 1;
        }

        var isSet = scope.TryGetValue(name, out var current) && current is not null;
        if (value[nameEnd] == '}')
        {
            if (isSet)
            {
                sb.Append(current);
            }
            else
            {
                sb.Append(value, start, nameEnd + 1 - start);
            }

            return nameEnd + 1;
        }

        var colon = value[nameEnd] == ':';
        var opPos = colon ? nameEnd + 1 : nameEnd;
        if (opPos >= value.Length || value[opPos] is not ('-' or '+'))
        {
            sb.Append('$');
            return start + 1;
        }

        var wordStart = opPos + 1;
        var close = FindClosingBrace(value, wordStart);
        if (close < 0)
        {
            sb.Append('$');
            return start + 1;
        }

        var word = Substitute(value[wordStart..close], scope);
        var isNonEmpty = !string.IsNullOrEmpty(current);
        var useValue = colon ? isNonEmpty : isSet;
        if (value[opPos] == '-')
        {
            sb.Append(useValue ? current : word);
        }
        else if (useValue)
        {
            sb.Append(word);
        }

        return close + 1;
    }

    /// <summary>Returns the index of the <c>}</c> that closes a brace opened before <paramref name="from"/>, or -1.</summary>
    private static int FindClosingBrace(string value, int from)
    {
        var depth = 1;
        for (var j = from; j < value.Length; j++)
        {
            if (value[j] == '{')
            {
                depth++;
            }
            else if (value[j] == '}' && --depth == 0)
            {
                return j;
            }
        }

        return -1;
    }

    private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static int NameEnd(string value, int from)
    {
        var j = from;
        while (j < value.Length && (char.IsAsciiLetterOrDigit(value[j]) || value[j] == '_'))
        {
            j++;
        }

        return j;
    }

    [GeneratedRegex(@"^#\s*([a-zA-Z]+)\s*=\s*(.*)$")]
    private static partial Regex DirectiveRegex();

    [GeneratedRegex(@"<<-?[""']?[A-Za-z_]")]
    private static partial Regex HeredocStartRegex();

    // Letters are listed in both cases instead of using IgnoreCase, which would also match
    // non-ASCII case-folding variants such as the Kelvin sign.
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.-]*$")]
    private static partial Regex StageNameRegex();
}
