using DockerfileDotnetLint.Parsing;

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

/// <summary>DNL007: a base image or <c>COPY --from</c> image uses a floating tag (<c>latest</c>, <c>lts</c>, none, ...).</summary>
public sealed class FloatingTagRule : DockerRule
{
    private static readonly HashSet<string> FloatingAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "latest", "stable", "edge", "lts", "current", "rolling", "nightly", "mainline", "main", "master", "dev",
    };

    /// <inheritdoc />
    public override string Id => "DNL007";

    /// <inheritdoc />
    public override string Title => "Base image uses a floating tag (latest, lts, stable or none)";

    /// <inheritdoc />
    public override Severity Severity => Severity.Warning;

    /// <inheritdoc />
    public override string Explanation =>
        "'latest' (or an omitted tag) jumps across major .NET versions without warning, breaking builds and runtime " +
        "compatibility. Use an explicit version tag such as 8.0 or 8.0-noble-chiseled.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages)
        {
            if (stage.Parent is null && CheckImage(stage.Image, stage.From.Line, stage) is { } baseDiagnostic)
            {
                yield return baseDiagnostic;
            }

            foreach (var copy in stage.OfKind("COPY"))
            {
                var from = copy.GetFlag("from");
                if (string.IsNullOrEmpty(from) || from.Contains('$', StringComparison.Ordinal) || context.Dockerfile.FindStage(from) is not null)
                {
                    continue;
                }

                if (CheckImage(ImageReference.Parse(from), copy.Line, stage) is { } copyDiagnostic)
                {
                    yield return copyDiagnostic;
                }
            }
        }
    }

    private Diagnostic? CheckImage(ImageReference image, int line, Stage stage)
    {
        if (image.HasUnresolvedVariables || image.Digest is not null
            || string.Equals(image.Repository, "scratch", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (image.Tag is null || FloatingAliases.Contains(image.Tag.Split('-')[0]))
        {
            return Report($"{image.Raw} uses a floating tag; pin an explicit version.", line, stage);
        }

        return null;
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

    private static readonly string[] ExtractedSuffixes = [".tar", ".tgz", ".tbz", ".tbz2", ".txz", ".gz", ".bz2", ".xz"];

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages)
        {
            foreach (var add in stage.OfKind("ADD"))
            {
                var sources = add.PositionalTokens.SkipLast(1).ToList();
                // Variable sources have an unknown extension, so their intent cannot be judged.
                if (sources.Any(s => s.StartsWith('$')))
                {
                    continue;
                }

                if (!sources.Any(IsExtractingOrRemote))
                {
                    yield return Report("ADD used for local files; use COPY.", add.Line, stage);
                }
            }
        }
    }

    private static bool IsExtractingOrRemote(string source)
    {
        if (source.Contains("://", StringComparison.Ordinal) || source.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (source.Contains(".tar.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ExtractedSuffixes.Any(suffix => source.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }
}
