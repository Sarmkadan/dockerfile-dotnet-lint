using System.Text;
using System.Text.Json;

namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// Splits instruction arguments into tokens, supporting JSON exec form and shell-like quoting.
/// </summary>
internal static class Tokenizer
{
    public static IReadOnlyList<string> Split(string arguments)
    {
        var trimmed = arguments.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            try
            {
                var items = JsonSerializer.Deserialize<string[]>(trimmed);
                if (items is not null)
                {
                    return items;
                }
            }
            catch (JsonException)
            {
                // Docker falls back to shell form when the JSON is invalid.
            }
        }

        var result = new List<string>();
        var current = new StringBuilder();
        char? quote = null;
        var hasToken = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }

                continue;
            }

            if (c is '"' or '\'')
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
