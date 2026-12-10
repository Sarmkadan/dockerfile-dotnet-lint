namespace DockerfileDotnetLint.Rules;

/// <summary>DNL006: a Microsoft image is not pinned by digest.</summary>
public sealed class DigestPinningRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL006";

    /// <inheritdoc />
    public override string Title => "mcr.microsoft.com image is not pinned by digest";

    /// <inheritdoc />
    public override Severity Severity => Severity.Info;

    /// <inheritdoc />
    public override string Explanation =>
        "Tags such as 8.0 are moved on every servicing release, so the same Dockerfile can produce different images. " +
        "Pin with 'image:tag@sha256:...' and let a bot (Renovate, Dependabot) bump the digest for reproducible builds.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages.Where(s => s.Parent is null && s.Image.IsMicrosoft && s.Image.Digest is null && !s.Image.HasUnresolvedVariables))
        {
            yield return Report($"{stage.Image.Raw} is not pinned by digest.", stage.From.Line, stage);
        }
    }
}

/// <summary>DNL007: an image uses <c>latest</c> or no tag at all.</summary>
public sealed class FloatingTagRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL007";

    /// <inheritdoc />
    public override string Title => "Base image uses a floating tag (latest or none)";

    /// <inheritdoc />
    public override Severity Severity => Severity.Warning;

    /// <inheritdoc />
    public override string Explanation =>
        "'latest' (or an omitted tag) jumps across major .NET versions without warning, breaking builds and runtime " +
        "compatibility. Use an explicit version tag such as 8.0 or 8.0-noble-chiseled.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages.Where(s => s.Parent is null))
        {
            var image = stage.Image;
            if (image.HasUnresolvedVariables || image.Digest is not null
                || string.Equals(image.Repository, "scratch", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (image.Tag is null || string.Equals(image.Tag, "latest", StringComparison.OrdinalIgnoreCase))
            {
                yield return Report($"{image.Raw} uses a floating tag; pin an explicit version.", stage.From.Line, stage);
            }
        }
    }
}

/// <summary>DNL012: ADD is used where COPY would do.</summary>
public sealed class AddInsteadOfCopyRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL012";

    /// <inheritdoc />
    public override string Title => "Use COPY instead of ADD for local files";

    /// <inheritdoc />
    public override Severity Severity => Severity.Info;

    /// <inheritdoc />
    public override string Explanation =>
        "ADD silently extracts archives and can fetch URLs, which makes builds less predictable. Use COPY for local files " +
        "and an explicit download step (with checksum) for remote content.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages)
        {
            foreach (var add in stage.OfKind("ADD"))
            {
                var sources = add.PositionalTokens.SkipLast(1).ToList();
                var isArchiveOrUrl = sources.Any(s => s.Contains("://", StringComparison.Ordinal)
                    || s.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) || s.Contains(".tar.", StringComparison.OrdinalIgnoreCase)
                    || s.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase));
                if (!isArchiveOrUrl)
                {
                    yield return Report("ADD used for local files; use COPY.", add.Line, stage);
                }
            }
        }
    }
}
