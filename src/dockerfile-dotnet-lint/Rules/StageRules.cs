using System.Text.RegularExpressions;

namespace DockerfileDotnetLint.Rules;

/// <summary>DNL001: the final stage is built on the SDK image.</summary>
public sealed class SdkInFinalStageRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL001";

    /// <inheritdoc />
    public override string Title => "Final stage uses the .NET SDK image";

    /// <inheritdoc />
    public override Severity Severity => Severity.Error;

    /// <inheritdoc />
    public override string Explanation =>
        "The SDK image is several hundred megabytes larger than aspnet/runtime/runtime-deps and ships compilers, " +
        "NuGet and source tooling into production. Build in an 'sdk' stage, 'dotnet publish' there, then copy the " +
        "publish output into a final stage based on mcr.microsoft.com/dotnet/aspnet (or runtime-deps for self-contained apps).";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (final is not null && final.Image.IsDotnet && final.Image.Flavor == "sdk")
        {
            yield return Report($"Final stage '{final.DisplayName}' is based on {final.Image.Raw}; copy publish output into an aspnet or runtime image instead.",
                final.From.Line, final);
        }
    }
}

/// <summary>DNL002: the image tag version does not match the project's target framework.</summary>
public sealed class TagTfmMismatchRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL002";

    /// <inheritdoc />
    public override string Title => "Base image version does not match the csproj target framework";

    /// <inheritdoc />
    public override Severity Severity => Severity.Error;

    /// <inheritdoc />
    public override string Explanation =>
        "A net8.0 app built on a 9.0 SDK or run on a 7.0 runtime either fails at startup or silently rolls forward. " +
        "Use mcr.microsoft.com/dotnet images whose tag major.minor matches the TargetFramework in the project file. " +
        "Pass --project when the csproj cannot be discovered from COPY instructions.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var expected = context.Dotnet.DotnetVersion;
        if (expected is null)
        {
            yield break;
        }

        foreach (var stage in context.Dockerfile.Stages.Where(s => s.Parent is null && s.Image.IsDotnet))
        {
            var actual = stage.Image.TagVersion;
            if (actual is null)
            {
                continue;
            }

            // The SDK may be newer than the target (it can build older TFMs); the runtime must match exactly.
            var mismatch = stage.Image.Flavor == "sdk" ? actual < expected : actual != expected;
            if (mismatch)
            {
                yield return Report($"Stage '{stage.DisplayName}' uses {stage.Image.Flavor}:{stage.Image.Tag} but the project targets net{expected}.",
                    stage.From.Line, stage);
            }
        }
    }
}

/// <summary>DNL003: the whole build context is copied before <c>dotnet restore</c>.</summary>
public sealed partial class CopyBeforeRestoreRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL003";

    /// <inheritdoc />
    public override string Title => "COPY of the whole context before dotnet restore busts the restore cache";

    /// <inheritdoc />
    public override Severity Severity => Severity.Warning;

    /// <inheritdoc />
    public override string Explanation =>
        "Docker invalidates every layer after a COPY whose inputs changed. Copying '.' before 'dotnet restore' means any " +
        "source edit re-downloads all NuGet packages. Copy only *.csproj (and Directory.*.props, NuGet.config, " +
        "packages.lock.json) first, run 'dotnet restore', then COPY the rest.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        foreach (var stage in context.Dockerfile.Stages)
        {
            Parsing.Instruction? broadCopy = null;
            foreach (var instruction in stage.Instructions)
            {
                if (instruction.Keyword is "COPY" or "ADD" && instruction.GetFlag("from") is null)
                {
                    var tokens = instruction.PositionalTokens;
                    if (tokens.Count >= 2 && tokens.Take(tokens.Count - 1).Any(t => t is "." or "./" or "*"))
                    {
                        broadCopy ??= instruction;
                    }
                }
                else if (instruction.Keyword == "RUN" && broadCopy is not null && RestoreRegex().IsMatch(instruction.Arguments))
                {
                    yield return Report($"COPY on line {broadCopy.Line} copies the whole context before 'dotnet restore' on line {instruction.Line}; copy project files first.",
                        broadCopy.Line, stage);
                    break;
                }
            }
        }
    }

    [GeneratedRegex(@"\bdotnet\s+restore\b")]
    private static partial Regex RestoreRegex();
}

/// <summary>DNL011: a self-contained app runs on a framework-dependent base image.</summary>
public sealed class SelfContainedBaseRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL011";

    /// <inheritdoc />
    public override string Title => "Self-contained app should use the runtime-deps image";

    /// <inheritdoc />
    public override Severity Severity => Severity.Info;

    /// <inheritdoc />
    public override string Explanation =>
        "A self-contained or native AOT publish already carries the runtime. Shipping it on aspnet or runtime duplicates " +
        "the framework in the image. Use mcr.microsoft.com/dotnet/runtime-deps for the final stage.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (context.Dotnet.SelfContained && final is not null && final.Image.IsDotnet && final.Image.Flavor is "aspnet" or "runtime")
        {
            yield return Report($"Project is self-contained but the final stage uses dotnet/{final.Image.Flavor}; use dotnet/runtime-deps.",
                final.From.Line, final);
        }
    }
}
