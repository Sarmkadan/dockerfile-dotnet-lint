using System.Text;
using System.Text.Json;

namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// Splits instruction arguments into tokens, supporting JSON exec form and shell-like quoting.
/// </summary>
internal static class Tokenizer
{
    /// <summary>
    /// Parses JSON exec form. Succeeds only for a JSON array whose elements are all non-null strings;
    /// anything else (invalid JSON, numbers, nulls, shell tests such as <c>[ -f x ]</c>) is shell form.
    /// </summary>
    /// <param name="arguments">Raw instruction arguments.</param>
    /// <param name="items">The array elements when exec form is recognised; an empty list otherwise.</param>
    internal static bool TryParseExecForm(string arguments, out IReadOnlyList<string> items)
    {
        items = Array.Empty<string>();
        var trimmed = arguments.Trim();
        if (!trimmed.StartsWith('[') || !trimmed.EndsWith(']'))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<string?[]>(trimmed);
            if (parsed is null || parsed.Any(s => s is null))
            {
                return false;
            }

            items = parsed.Select(s => s!).ToArray();
            return true;
        }
        catch (JsonException)
        {
            // Docker falls back to shell form when the JSON is invalid.
            return false;
        }
    }

    public static IReadOnlyList<string> Split(string arguments)
    {
        if (TryParseExecForm(arguments, out var items))
        {
            return items;
        }

        var trimmed = arguments.Trim();
        var result = new List<string>();
        var current = new StringBuilder();
        char? quote = null;
        var hasToken = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            // Backslash escapes follow Docker's default escape character ('\'); a Dockerfile that
            // declares "# escape=`" is not handled here because Tokenizer has no escape parameter.
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
                else if (c == '\\' && quote == '"' && i + 1 < trimmed.Length && (trimmed[i + 1] is '"' or '\\' or '$'))
                {
                    // Inside double quotes only \" \\ and \$ are escapes; any other backslash is literal.
                    current.Append(trimmed[++i]);
                }
                else
                {
                    current.Append(c);
                }

                continue;
            }

            if (c == '\\' && i + 1 < trimmed.Length)
            {
                // Outside quotes the escaped character is taken literally, including whitespace and quotes.
                // A trailing lone backslash falls through and is kept as-is.
                current.Append(trimmed[++i]);
                hasToken = true;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }

        if (hasToken)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}
