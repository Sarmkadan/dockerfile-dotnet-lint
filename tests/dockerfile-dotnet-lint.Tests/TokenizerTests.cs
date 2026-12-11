using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class TokenizerTests
{
    [Fact]
    public void Split_EscapedQuotesInsideDoubleQuotes_AreLiteral()
    {
        var expected = new[] { "A=x \"y\" z" };
        Assert.Equal(expected, Tokenizer.Split("A=\"x \\\"y\\\" z\""));
    }

    [Fact]
    public void Split_EscapedSpaceOutsideQuotes_DoesNotSplit()
    {
        var expected = new[] { "a b", "c" };
        Assert.Equal(expected, Tokenizer.Split("a\\ b c"));
    }

    [Fact]
    public void Split_BackslashInsideSingleQuotes_IsLiteral()
    {
        var expected = new[] { "a\\b" };
        Assert.Equal(expected, Tokenizer.Split("'a\\b'"));
    }

    [Fact]
    public void Split_TrailingLoneBackslash_IsKept()
    {
        var expected = new[] { "abc\\" };
        Assert.Equal(expected, Tokenizer.Split("abc\\"));
    }

    [Fact]
    public void Split_EmptyInput_ReturnsNoTokens()
    {
        Assert.Empty(Tokenizer.Split(""));
    }

    [Fact]
    public void Split_EmptyDoubleQuotedString_ReturnsEmptyToken()
    {
        var expected = new[] { "" };
        Assert.Equal(expected, Tokenizer.Split("\"\""));
    }
}
