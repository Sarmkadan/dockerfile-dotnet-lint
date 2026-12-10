namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// A single logical Dockerfile instruction after line continuations have been joined.
/// </summary>
/// <param name="Keyword">Upper-cased instruction keyword, for example <c>FROM</c> or <c>RUN</c>.</param>
/// <param name="Arguments">Raw argument text with continuations collapsed to single spaces.</param>
/// <param name="Line">1-based line where the instruction starts.</param>
/// <param name="EndLine">1-based line where the instruction ends.</param>
public sealed record Instruction(string Keyword, string Arguments, int Line, int EndLine)
{
    /// <summary>Gets a value indicating whether the arguments are in JSON exec form.</summary>
    public bool IsExecForm => Tokenizer.TryParseExecForm(Arguments, out _);

    /// <summary>Gets the arguments split into tokens, honouring JSON exec form and simple quoting.</summary>
    public IReadOnlyList<string> Tokens => Tokenizer.Split(Arguments);

    /// <summary>Returns <c>--name=value</c> flag values (for example <c>--from</c> or <c>--chown</c>).</summary>
    public string? GetFlag(string name)
    {
        var prefix = "--" + name + "=";
        foreach (var token in Tokens)
        {
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                break;
            }

            if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return token[prefix.Length..];
            }
        }

        return null;
    }

    /// <summary>Returns tokens with leading <c>--flag</c> tokens removed.</summary>
    public IReadOnlyList<string> PositionalTokens =>
        Tokens.SkipWhile(t => t.StartsWith("--", StringComparison.Ordinal)).ToList();
}
