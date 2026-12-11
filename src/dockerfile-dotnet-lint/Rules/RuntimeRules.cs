using System.Globalization;
using System.Text.Json;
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
        if (final is null || LastUser(final) is not { } found)
        {
            yield break;
        }

        var (owner, last) = found;
        var text = last.Arguments.Trim();
        var resolved = ResolveUser(owner, text);
        if (!IsRoot(resolved))
        {
            yield break;
        }

        var message = resolved == text
            ? $"Last USER in the final stage is '{text}'."
            : $"Last USER in the final stage is '{text}', which resolves to '{resolved}'.";
        yield return Report(message, last.Line, final);
    }

    /// <summary>UID that .NET 8+ images define as APP_UID for their built-in non-root 'app' user.</summary>
    private const string DefaultAppUid = "1654";

    /// <summary>Finds the last USER instruction visible in the stage, searching parent stages when the stage has none.</summary>
    private static (Stage Owner, Instruction User)? LastUser(Stage final)
    {
        for (var stage = final; stage is not null; stage = stage.Parent)
        {
            if (stage.OfKind("USER").LastOrDefault() is { } user)
            {
                return (stage, user);
            }
        }

        return null;
    }

    /// <summary>
    /// Expands variables in a USER argument using the owning stage's ARG and ENV values. An unset APP_UID resolves to
    /// the .NET default 1654, so <c>USER $APP_UID</c> is never mistaken for root. Other unknown variables stay verbatim.
    /// </summary>
    private static string ResolveUser(Stage owner, string arguments)
    {
        var scope = new Dictionary<string, string?>(owner.Args, StringComparer.Ordinal);
        foreach (var (name, value) in owner.Env)
        {
            scope[name] = value;
        }

        if (string.IsNullOrEmpty(scope.GetValueOrDefault("APP_UID")))
        {
            scope["APP_UID"] = DefaultAppUid;
        }

        return DockerfileParser.Substitute(arguments, scope).Trim();
    }

    /// <summary>True when the user part of a <c>user[:group]</c> value is root, by name or by UID 0.</summary>
    private static bool IsRoot(string resolved) => resolved.Split(':')[0] is "root" or "0";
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
        "writable /tmp. Set 'ENV DOTNET_EnableDiagnostics=0' in production images, or set the granular " +
        "DOTNET_EnableDiagnostics_IPC, _Debugger and _Profiler to 0 (all three are required; the COMPlus_ prefix is " +
        "accepted too). Set DOTNET_CLI_TELEMETRY_OPTOUT=1 in SDK stages.";

    private static readonly string[] GranularSuffixes = ["IPC", "Debugger", "Profiler"];

    /// <inheritdoc />
    public override IEnumerable<Diagnostic> Check(LintContext context)
    {
        var final = context.Dockerfile.FinalStage;
        if (final is null || !final.Image.IsDotnetAppImage || final.Image.Flavor == "sdk")
        {
            yield break;
        }

        if (IsDisabled(final))
        {
            yield break;
        }

        var hint = GranularSuffixes.Any(suffix => GranularValue(final, suffix) is not null)
            ? " (or set DOTNET_EnableDiagnostics_IPC, _Debugger and _Profiler to 0)"
            : string.Empty;
        yield return Report("Final stage does not set DOTNET_EnableDiagnostics=0." + hint, final.From.Line, final);
    }

    private static bool IsDisabled(Stage final)
    {
        if (final.Env.GetValueOrDefault("DOTNET_EnableDiagnostics") == "0"
            || final.Env.GetValueOrDefault("COMPlus_EnableDiagnostics") == "0")
        {
            return true;
        }

        return GranularSuffixes.All(suffix => GranularValue(final, suffix) == "0");
    }

    // The runtime reads DOTNET_ first and falls back to COMPlus_ only when the DOTNET_ variable is unset.
    private static string? GranularValue(Stage final, string suffix) =>
        final.Env.GetValueOrDefault("DOTNET_EnableDiagnostics_" + suffix)
        ?? final.Env.GetValueOrDefault("COMPlus_EnableDiagnostics_" + suffix);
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

        // Docker runs only the last HEALTHCHECK in the inherited chain; NONE disables the check.
        var hc = final.OfKindInherited("HEALTHCHECK").LastOrDefault();
        if (hc is null || (hc.PositionalTokens.Count > 0 && string.Equals(hc.PositionalTokens[0], "NONE", StringComparison.OrdinalIgnoreCase)))
        {
            yield break;
        }

        var cmd = CmdPrefixRegex().Match(hc.Arguments);
        if (!cmd.Success)
        {
            yield break;
        }

        var command = hc.Arguments[cmd.Length..].Trim();
        if (!Tokenizer.TryParseExecForm(command, out var items))
        {
            // Shell form runs through /bin/sh -c, which chiseled images do not contain.
            yield return Report(
                $"HEALTHCHECK uses shell form, but {final.Image.Raw} has no /bin/sh; use exec form with a binary that exists in the image.",
                hc.Line,
                final);
            yield break;
        }

        if (items.Count == 0)
        {
            yield break;
        }

        var tool = Path.GetFileName(items[0]);
        if (!HttpTools.Contains(tool, StringComparer.OrdinalIgnoreCase))
        {
            yield break;
        }

        var bundled = final.OfKindInherited("COPY").Any(c =>
            c.PositionalTokens.Any(t => string.Equals(Path.GetFileName(t.TrimEnd('/')), tool, StringComparison.OrdinalIgnoreCase)));
        if (!bundled)
        {
            yield return Report($"HEALTHCHECK calls '{tool}' but {final.Image.Raw} does not contain it.", hc.Line, final);
        }
    }

    private static readonly string[] HttpTools = ["curl", "wget"];

    [GeneratedRegex(@"^\s*(?:--\S+\s+)*CMD\s+", RegexOptions.IgnoreCase)]
    private static partial Regex CmdPrefixRegex();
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

        var scope = Scope(final);
        var exposed = final.OfKindInherited("EXPOSE")
            .SelectMany(e => e.Tokens)
            .SelectMany(t => ExposedPorts(DockerfileParser.Substitute(t, scope)))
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

    /// <summary>
    /// Expands one EXPOSE token into port numbers. Accepts <c>8080</c>, <c>8080/tcp</c> and ranges such as
    /// <c>8080-8090</c>; anything still containing an unresolved variable yields nothing.
    /// </summary>
    private static IEnumerable<int> ExposedPorts(string token)
    {
        var spec = token.Split('/')[0];
        var dash = spec.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            if (TryParsePort(spec, out var single))
            {
                yield return single;
            }

            yield break;
        }

        if (int.TryParse(spec[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var low)
            && int.TryParse(spec[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var high))
        {
            // Clamp to the valid port range; an empty intersection (or high < low) yields nothing.
            low = Math.Max(low, 1);
            high = Math.Min(high, 65535);
            for (var port = low; port <= high; port++)
            {
                yield return port;
            }
        }
    }

    /// <summary>
    /// Returns the ports Kestrel listens on in the stage, in Kestrel's precedence order: a command-line <c>--urls</c>,
    /// then <c>ASPNETCORE_URLS</c>, then <c>DOTNET_URLS</c>, then <c>ASPNETCORE_HTTP(S)_PORTS</c>, then the image default.
    /// An unresolved URL setting yields no ports, so nothing is reported for it.
    /// </summary>
    internal static HashSet<int> ListeningPorts(Stage stage, out string source)
    {
        var scope = Scope(stage);
        var ports = new HashSet<int>();

        if (CommandLineUrls(stage, scope) is { } commandLine)
        {
            source = "--urls";
            AddUrlPorts(commandLine, ports);
            return ports;
        }

        foreach (var key in new[] { "ASPNETCORE_URLS", "DOTNET_URLS" })
        {
            var urls = Resolve(stage, key, scope);
            if (!string.IsNullOrWhiteSpace(urls))
            {
                source = key;
                AddUrlPorts(urls, ports);
                return ports;
            }
        }

        var found = false;
        foreach (var key in new[] { "ASPNETCORE_HTTP_PORTS", "ASPNETCORE_HTTPS_PORTS" })
        {
            if (Resolve(stage, key, scope) is { } list)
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

    /// <summary>Adds the port of each <c>scheme://host[:port]</c> entry in a ';'-separated URL list.</summary>
    private static void AddUrlPorts(string urls, HashSet<int> ports)
    {
        foreach (var url in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = UrlRegex().Match(url);
            if (!match.Success)
            {
                continue;
            }

            if (match.Groups["port"].Success)
            {
                if (TryParsePort(match.Groups["port"].Value, out var explicitPort))
                {
                    ports.Add(explicitPort);
                }
            }
            else
            {
                // Kestrel defaults to 80 for http and 443 for https when the URL has no explicit port.
                ports.Add(string.Equals(match.Groups["scheme"].Value, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);
            }
        }
    }

    /// <summary>
    /// Finds the effective <c>--urls</c> value in the stage's ENTRYPOINT and CMD (exec or shell form). The last occurrence
    /// wins, as it does on the command line. Returns null when neither sets it.
    /// </summary>
    private static string? CommandLineUrls(Stage stage, IReadOnlyDictionary<string, string?> scope)
    {
        var words = new List<string>();
        if (stage.OfKindInherited("ENTRYPOINT").LastOrDefault() is { } entrypoint)
        {
            words.AddRange(Words(entrypoint));
        }

        if (stage.OfKindInherited("CMD").LastOrDefault() is { } cmd)
        {
            words.AddRange(Words(cmd));
        }

        string? urls = null;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == "--urls" && i + 1 < words.Count)
            {
                urls = words[++i];
            }
            else if (words[i]?.StartsWith("--urls=", StringComparison.Ordinal) == true)
            {
                urls = words[i]["--urls=".Length..];
            }
        }

        return urls is null ? null : DockerfileParser.Substitute(urls.Trim('"', '\''), scope);
    }

    /// <summary>Splits an exec-form JSON array into its strings, or falls back to shell-form tokens.</summary>
    private static IEnumerable<string> Words(Instruction instruction)
    {
        var text = instruction.Arguments.Trim();
        if (text.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize<List<string>>(text) ?? [];
            }
            catch (JsonException)
            {
                // Not a JSON array after all; treat it as shell form below.
            }
        }

        return instruction.Tokens;
    }

    /// <summary>Returns the value of an ENV key with variables expanded, or null when the key is not set.</summary>
    private static string? Resolve(Stage stage, string name, IReadOnlyDictionary<string, string?> scope) =>
        stage.Env.TryGetValue(name, out var raw) ? DockerfileParser.Substitute(raw, scope) : null;

    /// <summary>ARG values visible in the stage, overridden by ENV values, as used for variable expansion.</summary>
    private static Dictionary<string, string?> Scope(Stage stage)
    {
        var scope = new Dictionary<string, string?>(stage.Args, StringComparer.Ordinal);
        foreach (var (name, value) in stage.Env)
        {
            scope[name] = value;
        }

        return scope;
    }

    /// <summary>Parses a TCP port in 1..65535 without a sign or surrounding text.</summary>
    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    [GeneratedRegex(@"^(?<scheme>https?)://(?:\[[^\]]*\]|[^/:\s]*)(?::(?<port>\d+))?(?=/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();
}
