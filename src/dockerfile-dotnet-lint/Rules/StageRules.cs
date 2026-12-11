using System.Globalization;
using System.Text.RegularExpressions;
using DockerfileDotnetLint.Parsing;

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
        var targets = context.Dotnet.DotnetVersions;
        if (targets.Count == 0)
        {
            yield break;
        }

        // An explicit 'dotnet publish -f netX.Y' produces only that framework, so the runtime must match it.
        var published = PublishedFramework(context.Dockerfile);
        IReadOnlyList<Version> expected = published is null ? targets : [published];
        var highest = targets[^1];
        var targetList = string.Join(", ", expected.Select(v => $"net{v}"));

        foreach (var stage in context.Dockerfile.Stages.Where(s => s.Parent is null && s.Image.IsDotnet))
        {
            var actual = stage.Image.TagVersion;
            if (actual is null)
            {
                continue;
            }

            // The SDK may be newer than the target (it can build older TFMs) but must cover the highest one;
            // the runtime must be one of the targeted versions.
            var mismatch = stage.Image.Flavor == "sdk" ? actual < highest : !expected.Contains(actual);
            if (mismatch)
            {
                yield return Report($"Stage '{stage.DisplayName}' uses {stage.Image.Flavor}:{stage.Image.Tag} but the project targets {targetList}.",
                    stage.From.Line, stage);
            }
        }
    }

    private static readonly Regex PublishFrameworkRegex = new(@"\bdotnet\s+publish\b[^&;|]*?\s(?:-f|--framework)(?:\s+|=)net(\d+)\.(\d+)", RegexOptions.IgnoreCase);

    /// <summary>Returns the framework named by the first RUN <c>dotnet publish -f</c> or <c>--framework</c>, if any.</summary>
    private static Version? PublishedFramework(Dockerfile dockerfile)
    {
        foreach (var run in dockerfile.Instructions.Where(i => i.Keyword == "RUN"))
        {
            // Exec form quotes and commas are normalised so that ["dotnet", "publish", "-f", "net8.0"] matches too.
            var text = run.Arguments.Replace('"', ' ').Replace(',', ' ');
            var m = PublishFrameworkRegex.Match(text);
            if (m.Success)
            {
                return new Version(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            }
        }

        return null;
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
            Parsing.Instruction? firstContentCopy = null;
            foreach (var instruction in stage.Instructions)
            {
                if (instruction.Keyword is "COPY" or "ADD")
                {
                    if (firstContentCopy is null && CopiesContent(instruction))
                    {
                        firstContentCopy = instruction;
                    }
                }
                else if (instruction.Keyword == "RUN" && RestoresPackages(instruction))
                {
                    // Only the first restore step matters: later restores run against a cache that is already populated.
                    if (firstContentCopy is not null)
                    {
                        yield return Report($"COPY on line {firstContentCopy.Line} copies source content before the restore on line {instruction.Line}; copy project files first.",
                            firstContentCopy.Line, stage);
                    }

                    break;
                }
            }
        }
    }

    /// <summary>Returns true when a local COPY/ADD brings in anything other than project-only files.</summary>
    private static bool CopiesContent(Parsing.Instruction instruction)
    {
        if (instruction.GetFlag("from") is not null)
        {
            return false;
        }

        var tokens = instruction.PositionalTokens;
        return tokens.Count >= 2 && tokens.Take(tokens.Count - 1).Any(IsContentSource);
    }

    private static bool IsContentSource(string source)
    {
        // ADD from a URL does not read the build context.
        if (source.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        // A directory may hold sources, so it is content regardless of its name.
        if (source.EndsWith('/'))
        {
            return true;
        }

        var name = source[(source.LastIndexOf('/') + 1)..];
        return !ProjectOnlyNameRegex().IsMatch(name);
    }

    /// <summary>Returns true when the RUN executes a restore explicitly or implicitly (build/publish/test/run/pack without --no-restore).</summary>
    private static bool RestoresPackages(Parsing.Instruction run)
    {
        var command = run.IsExecForm ? string.Join(' ', run.Tokens) : run.Arguments;
        foreach (var segment in CommandSeparatorRegex().Split(command))
        {
            if (ExplicitRestoreRegex().IsMatch(segment))
            {
                return true;
            }

            if (ImplicitRestoreRegex().IsMatch(segment) && !segment.Contains("--no-restore", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // Project-only names: project and solution files, Directory.*.props/targets, NuGet.config, lock file, global.json.
    // Glob sources such as "*.csproj" or "*.sln*" are matched literally, so "*" alone is content.
    [GeneratedRegex(@"^(?:.*\.(?:cs|fs|vb)proj|.*\.sln[a-z*]*|Directory\..*\.(?:props|targets)|NuGet\.config|packages\.lock\.json|global\.json)$")]
    private static partial Regex ProjectOnlyNameRegex();

    [GeneratedRegex(@"\s*(?:&&|\|\||;|\|)\s*")]
    private static partial Regex CommandSeparatorRegex();

    [GeneratedRegex(@"\bdotnet\s+restore\b")]
    private static partial Regex ExplicitRestoreRegex();

    [GeneratedRegex(@"\bdotnet\s+(?:build|publish|run|test|pack)\b")]
    private static partial Regex ImplicitRestoreRegex();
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
        if (final is null || !final.Image.IsDotnet || final.Image.Flavor is not ("aspnet" or "runtime"))
        {
            yield break;
        }

        // A 'dotnet publish' flag on the command line overrides the csproj; the csproj only decides when there is none.
        var publishSelfContained = PublishCommandLineSelfContained(context.Dockerfile, out var publishLine);
        if (publishSelfContained is true)
        {
            yield return Report($"'dotnet publish' on line {publishLine} is self-contained but the final stage uses dotnet/{final.Image.Flavor}; use dotnet/runtime-deps.",
                publishLine, final);
        }
        else if (publishSelfContained is null && context.Dotnet.SelfContained)
        {
            yield return Report($"Project is self-contained but the final stage uses dotnet/{final.Image.Flavor}; use dotnet/runtime-deps.",
                final.From.Line, final);
        }
    }

    private static readonly Regex PublishArgumentsRegex = new(@"\bdotnet\s+publish\b(?<args>.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex CommandSeparatorRegex = new(@"&&|\|\||;|\|");

    // Each match is one self-contained setting, in order: --no-self-contained, --self-contained/--sc with an optional
    // true/false value, or -p:/--property: SelfContained=<bool> and PublishAot=true (PublishAot=false says nothing about it).
    private static readonly Regex SelfContainedFlagRegex = new(
        @"(?<=^|\s)(?:(?<no>--no-self-contained)|--(?:self-contained|sc)(?:(?:\s+|=)(?<value>true|false))?|(?:-p:|/p:|--property:)(?:SelfContained=(?<value>true|false)|PublishAot=true))(?=\s|$)",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Returns the self-contained setting of the last RUN <c>dotnet publish</c> that sets it on its command line, or null when none does.
    /// <paramref name="line"/> receives the line of that RUN instruction, or 0 when null is returned.
    /// </summary>
    private static bool? PublishCommandLineSelfContained(Dockerfile dockerfile, out int line)
    {
        bool? result = null;
        line = 0;
        foreach (var run in dockerfile.Instructions.Where(i => i.Keyword == "RUN"))
        {
            // Quotes are dropped so that quoted property values such as -p:SelfContained="true" match.
            var command = (run.IsExecForm ? string.Join(' ', run.Tokens) : run.Arguments).Replace("\"", "").Replace("'", "");
            foreach (var segment in CommandSeparatorRegex.Split(command))
            {
                var publish = PublishArgumentsRegex.Match(segment);
                if (!publish.Success)
                {
                    continue;
                }

                foreach (Match flag in SelfContainedFlagRegex.Matches(publish.Groups["args"].Value))
                {
                    var value = flag.Groups["value"];
                    result = flag.Groups["no"].Success ? false : !value.Success || value.Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    line = run.Line;
                }
            }
        }

        return result;
    }
}
