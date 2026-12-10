using System.Globalization;
using System.Text.RegularExpressions;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Rules;

/// <summary>DNL004: the final stage never switches away from root.</summary>
public sealed class MissingUserRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL004";

    /// <inheritdoc />
    public override string Title => "Final stage has no USER instruction";

    /// <inheritdoc />
    public override Severity Severity => Severity.Warning;

    /// <inheritdoc />
    public override string Explanation =>
        "Non-chiseled .NET images run as root by default. Since .NET 8 every image ships a non-root 'app' user " +
        "(UID 1654); add 'USER app' (or USER $APP_UID) to the final stage. Chiseled images already default to it.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (final is null || final.Image.IsChiseled || string.Equals(final.Image.Repository, "scratch", StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        if (!final.OfKindInherited("USER").Any())
        {
            yield return Report($"Final stage '{final.DisplayName}' runs as root; add 'USER app'.", final.From.Line, final);
        }
    }
}

/// <summary>DNL005: the final stage explicitly ends up as root.</summary>
public sealed class RootUserRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL005";

    /// <inheritdoc />
    public override string Title => "Final stage runs as root";

    /// <inheritdoc />
    public override Severity Severity => Severity.Error;

    /// <inheritdoc />
    public override string Explanation =>
        "The last USER instruction of the final stage decides who the container runs as. 'USER root' or 'USER 0' there " +
        "gives a compromised app full control of the container. Switch back to 'USER app' after privileged steps.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        var last = final?.OfKindInherited("USER").LastOrDefault();
        if (last is null)
        {
            yield break;
        }

        var user = last.Arguments.Trim().Split(':')[0];
        if (user is "root" or "0")
        {
            yield return Report($"Last USER in the final stage is '{last.Arguments.Trim()}'.", last.Line, final);
        }
    }
}

/// <summary>DNL008: the final stage does not disable the diagnostics IPC channel.</summary>
public sealed class DotnetEnvHardeningRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL008";

    /// <inheritdoc />
    public override string Title => "Missing DOTNET_ environment hardening";

    /// <inheritdoc />
    public override Severity Severity => Severity.Info;

    /// <inheritdoc />
    public override string Explanation =>
        "By default the runtime opens a diagnostics IPC socket that allows attaching debuggers and profilers and needs a " +
        "writable /tmp. Set 'ENV DOTNET_EnableDiagnostics=0' in production images (and DOTNET_CLI_TELEMETRY_OPTOUT=1 in SDK stages).";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (!IsDotnetFinal(final) || final!.Image.Flavor == "sdk")
        {
            yield break;
        }

        var value = final.Env.GetValueOrDefault("DOTNET_EnableDiagnostics");
        if (value != "0")
        {
            yield return Report("Final stage does not set DOTNET_EnableDiagnostics=0.", final.From.Line, final);
        }
    }
}

/// <summary>DNL009: HEALTHCHECK relies on curl or wget in an image that does not contain them.</summary>
public sealed partial class HealthcheckToolRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL009";

    /// <inheritdoc />
    public override string Title => "HEALTHCHECK uses curl/wget that chiseled images do not contain";

    /// <inheritdoc />
    public override Severity Severity => Severity.Error;

    /// <inheritdoc />
    public override string Explanation =>
        "Chiseled and distroless .NET images have no shell, curl or wget, so such a HEALTHCHECK always fails and the " +
        "container is reported unhealthy. Ship a tiny health probe binary, use the orchestrator's HTTP probe, or copy a " +
        "static curl into the image.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (final is null || !final.Image.IsChiseled)
        {
            yield break;
        }

        var bringsTool = final.OfKind("COPY").Any(c => ToolRegex().IsMatch(c.Arguments));
        foreach (var hc in final.OfKindInherited("HEALTHCHECK"))
        {
            var match = ToolRegex().Match(hc.Arguments);
            if (match.Success && !bringsTool)
            {
                yield return Report($"HEALTHCHECK calls '{match.Value}' but {final.Image.Raw} does not contain it.", hc.Line, final);
            }
        }
    }

    [GeneratedRegex(@"\b(curl|wget)\b")]
    private static partial Regex ToolRegex();
}

/// <summary>DNL010: the port Kestrel listens on is not in EXPOSE.</summary>
public sealed partial class PortMismatchRule : DockerRule
{
    /// <inheritdoc />
    public override string Id => "DNL010";

    /// <inheritdoc />
    public override string Title => "ASPNETCORE_URLS/HTTP_PORTS port does not match EXPOSE";

    /// <inheritdoc />
    public override Severity Severity => Severity.Warning;

    /// <inheritdoc />
    public override string Explanation =>
        "Kestrel listens on ASPNETCORE_URLS / ASPNETCORE_HTTP_PORTS, defaulting to 8080 since .NET 8 (80 before). If " +
        "EXPOSE lists a different port, port mappings and orchestrator probes hit a closed port. Make them agree.";

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (final is null)
        {
            yield break;
        }

        var exposed = final.OfKindInherited("EXPOSE")
            .SelectMany(e => e.Tokens)
            .Select(t => int.TryParse(t.Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : -1)
            .Where(p => p > 0)
            .ToHashSet();
        if (exposed.Count == 0)
        {
            yield break;
        }

        var listening = ListeningPorts(final, out var source);
        if (listening.Count == 0 || listening.Overlaps(exposed))
        {
            yield break;
        }

        var line = final.OfKindInherited("EXPOSE").First().Line;
        yield return Report($"App listens on {string.Join(", ", listening.Order())} ({source}) but EXPOSE lists {string.Join(", ", exposed.Order())}.",
            line, final);
    }

    internal static HashSet<int> ListeningPorts(Stage stage, out string source)
    {
        var ports = new HashSet<int>();
        if (stage.Env.TryGetValue("ASPNETCORE_URLS", out var urls))
        {
            source = "ASPNETCORE_URLS";
            foreach (Match m in UrlPortRegex().Matches(urls))
            {
                ports.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
            }

            return ports;
        }

        var found = false;
        foreach (var key in new[] { "ASPNETCORE_HTTP_PORTS", "ASPNETCORE_HTTPS_PORTS" })
        {
            if (stage.Env.TryGetValue(key, out var list))
            {
                found = true;
                foreach (var part in list.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var p))
                    {
                        ports.Add(p);
                    }
                }
            }
        }

        if (found)
        {
            source = "ASPNETCORE_HTTP(S)_PORTS";
            return ports;
        }

        source = "image default";
        if (stage.Image.IsDotnet && stage.Image.Flavor == "aspnet" && stage.Image.TagVersion is { } v)
        {
            ports.Add(v.Major >= 8 ? 8080 : 80);
        }

        return ports;
    }

    [GeneratedRegex(@":(\d+)(?=/|;|$)")]
    private static partial Regex UrlPortRegex();
}
