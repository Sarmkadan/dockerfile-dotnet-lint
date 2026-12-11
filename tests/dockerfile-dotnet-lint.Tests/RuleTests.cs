using DockerfileDotnetLint.Dotnet;
using static DockerfileDotnetLint.Tests.TestUtil;

namespace DockerfileDotnetLint.Tests;

public class RuleTests
{
    private const string Pin = "@sha256:0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void Dnl001_SdkFinalStage_IsReported_IncludingViaParentStage()
    {
        Assert.Contains("DNL001", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0\nRUN dotnet run\n"));
        Assert.Contains("DNL001", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nFROM build AS final\n"));
        Assert.DoesNotContain("DNL001", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n"));
    }

    [Fact]
    public void Dnl002_RuntimeTagMustMatchTfm_SdkMayBeNewer()
    {
        const string df = "FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:9.0\n";
        var diags = Lint(df, Project("net8.0")).Where(d => d.RuleId == "DNL002").ToList();
        var d = Assert.Single(diags);
        Assert.Equal(2, d.Line);
        Assert.DoesNotContain(Lint(df, Project("net9.0")), x => x.RuleId == "DNL002");
        Assert.Contains("DNL002", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0\n", Project("net9.0")));
    }

    [Fact]
    public void Dnl002_MultiTarget_AcceptsAnyTargetedRuntime()
    {
        var dotnet = new DotnetContext([new ProjectInfo("App.csproj", ["net8.0", "net9.0"], false, false, true, null)]);
        Assert.DoesNotContain("DNL002", Ids("FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:9.0\n", dotnet));
        Assert.DoesNotContain("DNL002", Ids("FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n", dotnet));
        var d = Assert.Single(Lint("FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:7.0\n", dotnet), x => x.RuleId == "DNL002");
        Assert.Equal(2, d.Line);
    }

    [Fact]
    public void Dnl002_MultiTarget_SdkMustCoverHighestTarget()
    {
        var dotnet = new DotnetContext([new ProjectInfo("App.csproj", ["net8.0", "net9.0"], false, false, true, null)]);
        var d = Assert.Single(Lint("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n", dotnet), x => x.RuleId == "DNL002");
        Assert.Equal(1, d.Line);
    }

    [Fact]
    public void Dnl002_PublishFrameworkFlag_NarrowsRuntime()
    {
        var dotnet = new DotnetContext([new ProjectInfo("App.csproj", ["net8.0", "net9.0"], false, false, true, null)]);
        var d = Assert.Single(Lint("FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build\nRUN dotnet publish -f net8.0 -o /app\nFROM mcr.microsoft.com/dotnet/aspnet:9.0\n", dotnet), x => x.RuleId == "DNL002");
        Assert.Equal(3, d.Line);
    }

    [Fact]
    public void Dnl002_WithoutProject_IsSilent()
    {
        Assert.DoesNotContain("DNL002", Ids("FROM mcr.microsoft.com/dotnet/aspnet:6.0\n"));
    }

    [Fact]
    public void Dnl003_CopyDotBeforeRestore_IsReported()
    {
        var diag = Assert.Single(Lint("FROM mcr.microsoft.com/dotnet/sdk:8.0\nCOPY . .\nRUN dotnet restore\n"), d => d.RuleId == "DNL003");
        Assert.Equal(2, diag.Line);
        Assert.DoesNotContain("DNL003", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0\nCOPY *.csproj .\nRUN dotnet restore\nCOPY . .\nRUN dotnet publish\n"));
    }

    [Theory]
    [InlineData("COPY . .\nRUN dotnet restore", true)]
    [InlineData("COPY src/ src/\nRUN dotnet restore src/App/App.csproj", true)]
    [InlineData("COPY src/App/App.csproj src/App/\nCOPY src/ src/\nRUN dotnet restore src/App/App.csproj", true)]
    [InlineData("COPY . .\nRUN dotnet publish App.csproj", true)]
    [InlineData("COPY . .\nRUN [\"dotnet\", \"publish\", \"App.csproj\"]", true)]
    [InlineData("COPY . .\nRUN dotnet build --no-restore && dotnet publish App.csproj", true)]
    [InlineData("COPY src/ src/\nWORKDIR /src\nRUN dotnet restore", true)]
    [InlineData("COPY *.sln ./\nCOPY src/*.cs src/\nRUN dotnet restore", true)]
    [InlineData("COPY [\"src/App/App.csproj\", \"src/App/\"]\nRUN dotnet restore src/App/App.csproj", false)]
    [InlineData("COPY src/App/App.csproj src/App/\nRUN dotnet restore src/App/App.csproj", false)]
    [InlineData("COPY *.csproj Directory.Build.props Directory.Packages.props NuGet.config global.json packages.lock.json ./\nRUN dotnet restore", false)]
    [InlineData("COPY *.sln* ./\nCOPY src/App/*.csproj src/App/\nRUN dotnet publish --no-restore", false)]
    [InlineData("COPY *.csproj ./\nRUN dotnet publish", false)]
    [InlineData("RUN dotnet restore\nCOPY . .\nRUN dotnet publish --no-restore", false)]
    [InlineData("COPY . .\nRUN dotnet publish --no-restore App.csproj", false)]
    [InlineData("COPY . .\nRUN dotnet tool restore", false)]
    [InlineData("COPY --from=build /out /app\nRUN dotnet restore", false)]
    [InlineData("ADD https://example.com/Api.csproj /src/\nRUN dotnet restore", false)]
    [InlineData("COPY . .", false)]
    public void Dnl003_ContentCopyBeforeRestore(string body, bool expected)
    {
        Assert.Equal(expected, Ids($"FROM mcr.microsoft.com/dotnet/sdk:8.0\n{body}\n").Contains("DNL003"));
    }

    [Fact]
    public void Dnl003_ReportsFirstContentCopy_AndRestoreLine()
    {
        const string df = "FROM mcr.microsoft.com/dotnet/sdk:8.0\nCOPY src/App/App.csproj src/App/\nCOPY src/ src/\nRUN dotnet restore\n";
        var diag = Assert.Single(Lint(df), d => d.RuleId == "DNL003");
        Assert.Equal(3, diag.Line);
        Assert.Contains("line 4", diag.Message);
    }

    [Theory]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0", "", true)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0", "USER app", false)]
    [InlineData("mcr.microsoft.com/dotnet/runtime-deps:8.0", "", true)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0-noble-chiseled", "", false)]
    [InlineData("mcr.microsoft.com/dotnet/runtime-deps:8.0-noble-chiseled", "", false)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0-distroless", "", false)]
    public void Dnl004_MissingUser_SkipsChiseledAndDistrolessImages(string image, string body, bool expected)
    {
        Assert.Equal(expected, Ids($"FROM {image}\n{body}\n").Contains("DNL004"));
    }

    [Theory]
    [InlineData("USER root", true)]
    [InlineData("USER 0:0", true)]
    [InlineData("USER root:app", true)]
    [InlineData("USER 0:app", true)]
    [InlineData("USER root\nRUN chown app /data\nUSER app", false)]
    [InlineData("USER $APP_UID", false)]
    [InlineData("USER ${APP_UID}", false)]
    [InlineData("USER ${APP_UID:-0}", false)]
    [InlineData("USER app:app", false)]
    [InlineData("USER 1654:1654", false)]
    [InlineData("ARG APP_UID=0\nUSER ${APP_UID}", true)]
    [InlineData("ARG APP_UID=0\nUSER $APP_UID:app", true)]
    [InlineData("ARG APP_UID=1654\nUSER $APP_UID", false)]
    [InlineData("ARG APP_UID\nUSER $APP_UID", false)]
    [InlineData("ENV APP_UID=0\nUSER $APP_UID", true)]
    [InlineData("ARG RUN_AS=root\nUSER ${RUN_AS}", true)]
    [InlineData("ARG RUN_AS\nUSER $RUN_AS", false)]
    public void Dnl005_LastUserRoot_IsReported(string users, bool expected)
    {
        var ids = Ids($"FROM mcr.microsoft.com/dotnet/aspnet:8.0\n{users}\n");
        Assert.Equal(expected, ids.Contains("DNL005"));
    }

    [Fact]
    public void Dnl006_UnpinnedMcrImage_IsReported()
    {
        Assert.Contains("DNL006", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\n"));
        Assert.DoesNotContain("DNL006", Ids($"FROM mcr.microsoft.com/dotnet/aspnet:8.0{Pin}\n"));
        Assert.DoesNotContain("DNL006", Ids("FROM ubuntu:24.04\n"));
    }

    [Theory]
    [InlineData("mcr.microsoft.com/dotnet/aspnet", true)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:latest", true)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0", false)]
    [InlineData("scratch", false)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:${TAG}", false)]
    [InlineData("node:lts", true)]
    [InlineData("node:lts-alpine", true)]
    [InlineData("ubuntu:rolling", true)]
    [InlineData("nginx:stable-alpine", true)]
    [InlineData("ghcr.io/org/tool:main", true)]
    [InlineData("node:22-bookworm", false)]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:8.0-alpine", false)]
    [InlineData("ubuntu:latest@sha256:0000000000000000000000000000000000000000000000000000000000000000", false)]
    public void Dnl007_FloatingTag(string image, bool expected)
    {
        Assert.Equal(expected, Ids($"FROM {image}\n").Contains("DNL007"));
    }

    [Fact]
    public void Dnl007_CopyFromExternalImage_IsChecked()
    {
        var latest = Lint("FROM alpine:3.20\nCOPY --from=ghcr.io/astral-sh/uv:latest /uv /bin/uv\n").Where(d => d.RuleId == "DNL007").ToList();
        Assert.Single(latest);
        Assert.Equal(2, latest[0].Line);

        Assert.DoesNotContain("DNL007", Ids("FROM alpine:3.20\nCOPY --from=ghcr.io/astral-sh/uv:0.5.1 /uv /bin/uv\n"));

        var untagged = Lint("FROM alpine:3.20\nCOPY --from=busybox /bin/sh /bin/sh\n").Where(d => d.RuleId == "DNL007").ToList();
        Assert.Single(untagged);
        Assert.Equal(2, untagged[0].Line);
    }

    [Fact]
    public void Dnl007_CopyFromStage_IsNotAnImage()
    {
        Assert.DoesNotContain("DNL007", Ids("FROM alpine:3.20 AS build\nFROM alpine:3.20\nCOPY --from=build /a /a\nCOPY --from=0 /b /b\nCOPY --from=$SRC /c /c\n"));
    }

    [Fact]
    public void Dnl008_DiagnosticsEnv_RequiredOnDotnetRuntimeStage()
    {
        Assert.Contains("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\n"));
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics=0\n"));
        Assert.DoesNotContain("DNL008", Ids("FROM node:22\n"));
    }

    [Fact]
    public void Dnl008_SkipsFrameworkAndToolImages()
    {
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/framework/aspnet:4.8\n"));
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/monitor:8\n"));
    }

    [Fact]
    public void Dnl008_AcceptsLegacyComPlusVariable()
    {
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV COMPlus_EnableDiagnostics=0\n"));
    }

    [Fact]
    public void Dnl008_GranularVariables_AllZero_IsClean()
    {
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics_IPC=0 DOTNET_EnableDiagnostics_Debugger=0 COMPlus_EnableDiagnostics_Profiler=0\n"));
    }

    [Fact]
    public void Dnl008_OnlyIpcZero_IsReportedWithHint()
    {
        var diagnostics = Lint("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics_IPC=0\n");
        var diagnostic = Assert.Single(diagnostics, d => d.RuleId == "DNL008");
        Assert.Contains("DOTNET_EnableDiagnostics_IPC, _Debugger and _Profiler to 0", diagnostic.Message);
    }

    [Fact]
    public void Dnl008_CompPlusPrefix_IsAccepted()
    {
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV COMPlus_EnableDiagnostics_IPC=0 COMPlus_EnableDiagnostics_Debugger=0 COMPlus_EnableDiagnostics_Profiler=0\n"));
    }

    [Fact]
    public void Dnl008_QuotedZero_IsAccepted()
    {
        Assert.DoesNotContain("DNL008", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV DOTNET_EnableDiagnostics=\"0\"\n"));
    }

    [Fact]
    public void Dnl002_IgnoresFrameworkImages()
    {
        Assert.DoesNotContain("DNL002", Ids("FROM mcr.microsoft.com/dotnet/framework/aspnet:4.8\n", Project("net8.0")));
    }

    [Fact]
    public void Dnl009_CurlHealthcheckOnChiseled_IsReported()
    {
        const string hc = "HEALTHCHECK --interval=30s CMD curl -f http://localhost:8080/health || exit 1\n";
        Assert.Contains("DNL009", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\n" + hc));
        Assert.DoesNotContain("DNL009", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\n" + hc));
        Assert.DoesNotContain("DNL009", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\nCOPY --from=tools /usr/bin/curl /usr/bin/curl\nHEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n"));
    }

    [Fact]
    public void Dnl009_ShellFormOnChiseled_IsReported()
    {
        var diags = Lint("FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\nHEALTHCHECK CMD /app/probe\n").Where(d => d.RuleId == "DNL009").ToList();
        var d = Assert.Single(diags);
        Assert.Contains("shell form", d.Message);
        Assert.Equal(2, d.Line);
    }

    [Fact]
    public void Dnl009_ExecFormProbe_IsAccepted()
    {
        Assert.DoesNotContain("DNL009", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\nHEALTHCHECK CMD [\"/app/probe\"]\n"));
    }

    [Fact]
    public void Dnl009_ExecFormCurl_IsReported()
    {
        var diags = Lint("FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\nHEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n").Where(d => d.RuleId == "DNL009").ToList();
        var d = Assert.Single(diags);
        Assert.Contains("curl", d.Message);
    }

    [Fact]
    public void Dnl009_HealthcheckNone_OverridesInherited()
    {
        const string dockerfile =
            "FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled AS base\n" +
            "HEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n" +
            "FROM base\n" +
            "HEALTHCHECK NONE\n";
        Assert.DoesNotContain("DNL009", Ids(dockerfile));
    }

    [Fact]
    public void Dnl009_OnlyLastHealthcheckCounts()
    {
        Assert.DoesNotContain("DNL009", Ids(
            "FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\n" +
            "HEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n" +
            "HEALTHCHECK CMD [\"/app/probe\"]\n"));

        var diags = Lint(
            "FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\n" +
            "HEALTHCHECK CMD [\"/app/probe\"]\n" +
            "HEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n").Where(d => d.RuleId == "DNL009").ToList();
        var d = Assert.Single(diags);
        Assert.Equal(3, d.Line);
    }

    [Fact]
    public void Dnl009_UnrelatedCopyMentioningCurl_DoesNotExempt()
    {
        Assert.Contains("DNL009", Ids(
            "FROM mcr.microsoft.com/dotnet/aspnet:8.0-jammy-chiseled\n" +
            "COPY curl-config.json /app/\n" +
            "HEALTHCHECK CMD [\"curl\", \"-f\", \"http://localhost:8080/health\"]\n"));
    }

    [Theory]
    [InlineData("ENV ASPNETCORE_URLS=http://+:5000\nEXPOSE 80", true)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:5000;https://+:5001\nEXPOSE 5001/tcp", false)]
    [InlineData("ENV ASPNETCORE_HTTP_PORTS=9000\nEXPOSE 8080", true)]
    [InlineData("EXPOSE 80", true)]
    [InlineData("EXPOSE 8080", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:5000", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://+\nEXPOSE 8080", true)]
    [InlineData("ENV ASPNETCORE_URLS=http://+\nEXPOSE 80", false)]
    [InlineData("ENV ASPNETCORE_URLS=https://+\nEXPOSE 8443", true)]
    [InlineData("ENV ASPNETCORE_URLS=https://+\nEXPOSE 443", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://[::]:5000\nEXPOSE 5000", false)]
    [InlineData("ARG PORT=5005\nENV ASPNETCORE_URLS=http://+:${PORT}\nEXPOSE 8080", true)]
    [InlineData("ARG PORT=5005\nENV ASPNETCORE_URLS=http://+:$PORT\nEXPOSE 5005", false)]
    [InlineData("ARG PORT=8080\nEXPOSE ${PORT}", false)]
    [InlineData("ARG PORT=5005\nEXPOSE ${PORT}\nENV ASPNETCORE_URLS=http://+:8080", true)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:$PORT\nEXPOSE 8080", false)]
    [InlineData("EXPOSE ${PORT}\nENV ASPNETCORE_URLS=http://+:5000", false)]
    [InlineData("EXPOSE 8080-8090", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:5000\nEXPOSE 8080-8090", true)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:5000\nEXPOSE 4990-5000/tcp", false)]
    [InlineData("ENV DOTNET_URLS=http://+:5000\nEXPOSE 8080", true)]
    [InlineData("ENV DOTNET_URLS=http://+:5000\nENV ASPNETCORE_URLS=http://+:6000\nEXPOSE 6000", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:6000\nENV ASPNETCORE_HTTP_PORTS=8080\nEXPOSE 6000", false)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:6000\nENV ASPNETCORE_HTTP_PORTS=8080\nEXPOSE 8080", true)]
    [InlineData("ENTRYPOINT [\"dotnet\",\"App.dll\",\"--urls\",\"http://+:5000\"]\nEXPOSE 8080", true)]
    [InlineData("ENTRYPOINT [\"dotnet\",\"App.dll\",\"--urls\",\"http://+:5000\"]\nEXPOSE 5000", false)]
    [InlineData("ENTRYPOINT [\"dotnet\",\"App.dll\",\"--urls=http://+:5000\"]\nEXPOSE 8080", true)]
    [InlineData("ENTRYPOINT dotnet App.dll --urls http://+:5000\nEXPOSE 8080", true)]
    [InlineData("ENV ASPNETCORE_URLS=http://+:6000\nCMD [\"--urls\",\"http://+:5000\"]\nEXPOSE 5000", false)]
    public void Dnl010_PortMismatch(string body, bool expected)
    {
        Assert.Equal(expected, Ids($"FROM mcr.microsoft.com/dotnet/aspnet:8.0\n{body}\n").Contains("DNL010"));
    }

    [Fact]
    public void Dnl010_PreNet8DefaultPortIs80()
    {
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:7.0\nEXPOSE 80\n"));
    }

    [Fact]
    public void Dnl010_ExposeRange_CoversListeningPort_IsClean()
    {
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:8005\nEXPOSE 8000-8010\n"));
    }

    [Fact]
    public void Dnl010_ExposeRange_NotCovering_IsReported()
    {
        Assert.Contains("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:8005\nEXPOSE 443 8000-8004\n"));
    }

    [Fact]
    public void Dnl010_ExposeVariable_ResolvedFromArg_IsClean()
    {
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nARG PORT=8080\nENV ASPNETCORE_HTTP_PORTS=$PORT\nEXPOSE $PORT\n"));
    }

    [Fact]
    public void Dnl010_ExposeVariableMismatch_IsReported()
    {
        Assert.Contains("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nARG PORT=8080\nENV ASPNETCORE_HTTP_PORTS=9000\nEXPOSE 443 $PORT\n"));
    }

    [Fact]
    public void Dnl010_ExposeInvalidPorts_AreIgnored()
    {
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:8080\nEXPOSE 0 70000 abc\n"));
    }

    [Fact]
    public void Dnl010_ExposeProtoSuffixAndRange()
    {
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:8005\nEXPOSE 8000-8010/udp\n"));
    }

    [Fact]
    public void Dnl010_ExposeRangeAboveMaxPort_IsClampedToValidPorts()
    {
        Assert.Contains("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:8080\nEXPOSE 65530-70000\n"));
        Assert.DoesNotContain("DNL010", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\nENV ASPNETCORE_URLS=http://+:65533\nEXPOSE 65530-70000\n"));
    }

    [Fact]
    public void Dnl011_SelfContainedOnAspnet_IsReported()
    {
        Assert.Contains("DNL011", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\n", Project("net8.0", selfContained: true)));
        Assert.DoesNotContain("DNL011", Ids("FROM mcr.microsoft.com/dotnet/runtime-deps:8.0\n", Project("net8.0", selfContained: true)));
        Assert.DoesNotContain("DNL011", Ids("FROM mcr.microsoft.com/dotnet/aspnet:8.0\n", Project("net8.0")));
    }

    [Theory]
    [InlineData("--self-contained", true)]
    [InlineData("--sc", true)]
    [InlineData("--self-contained true -r linux-x64", true)]
    [InlineData("-p:PublishAot=true", true)]
    [InlineData("/p:SelfContained=TRUE", true)]
    [InlineData("-r linux-x64", false)]
    [InlineData("--self-contained false", false)]
    [InlineData("", false)]
    public void Dnl011_PublishFlags(string flags, bool expected)
    {
        Assert.Equal(expected, Ids($"FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nRUN dotnet publish -c Release {flags} -o /app\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n").Contains("DNL011"));
    }

    [Fact]
    public void Dnl011_NoSelfContainedFlag_OverridesProject()
    {
        Assert.DoesNotContain("DNL011", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nRUN dotnet publish -c Release --no-self-contained -o /app\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n", Project("net8.0", selfContained: true)));
    }

    [Fact]
    public void Dnl011_FlagOnOtherCommand_IsIgnored()
    {
        Assert.DoesNotContain("DNL011", Ids("FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build\nRUN dotnet publish -o /app && tool --self-contained\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n"));
    }

    [Fact]
    public void Dnl012_AddForLocalFiles_ButNotArchives()
    {
        Assert.Contains("DNL012", Ids("FROM alpine:3.20\nADD app/ /app/\n"));
        Assert.DoesNotContain("DNL012", Ids("FROM alpine:3.20\nADD rootfs.tar.gz /\n"));
    }

    [Theory]
    [InlineData("ADD app.txz /opt/", false)]
    [InlineData("ADD data.gz /d/", false)]
    [InlineData("ADD git@github.com:o/r.git /src", false)]
    [InlineData("ADD $PKG /opt/", false)]
    [InlineData("ADD src/ /app/", true)]
    [InlineData("ADD --chown=app app.zip /app/", true)]
    [InlineData("ADD APP.TGZ /opt/", false)]
    public void Dnl012_Sources(string add, bool reported)
    {
        Assert.Equal(reported, Ids($"FROM mcr.microsoft.com/dotnet/aspnet:8.0\n{add}\n").Contains("DNL012"));
    }

    [Fact]
    public void GoodFixture_HasNoFindings()
    {
        var dir = Fixture("good");
        var df = Parsing.DockerfileParser.ParseFile(Path.Combine(dir, "Dockerfile"));
        var diags = new Linter().Lint(df, Dotnet.DotnetContext.Discover(df, dir));
        Assert.Empty(diags);
    }

    [Fact]
    public void BadFixture_ReportsExpectedRules()
    {
        var df = Parsing.DockerfileParser.ParseFile(Fixture("bad", "Dockerfile"));
        var ctx = Dotnet.DotnetContext.FromProjects([Fixture("bad", "Api.csproj")]);
        var ids = new Linter().Lint(df, ctx).Select(d => d.RuleId).ToHashSet();
        Assert.Superset(new HashSet<string> { "DNL001", "DNL003", "DNL005", "DNL006", "DNL007", "DNL010" }, ids);
    }

    [Fact]
    public void Registry_RulesAreUniqueContiguousAndExplained()
    {
        var all = Rules.RuleRegistry.All;
        var ids = all.Select(r => r.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Matches("^DNL\\d{3}$", id));

        var sorted = ids.OrderBy(id => id, StringComparer.Ordinal).ToList();
        var expected = Enumerable.Range(1, all.Count).Select(n => $"DNL{n:000}").ToList();
        Assert.Equal(expected, sorted);
        Assert.Equal(sorted, ids);

        Assert.All(all, r => Assert.False(string.IsNullOrWhiteSpace(r.Title)));
        Assert.All(all, r => Assert.False(string.IsNullOrWhiteSpace(r.Explanation)));
    }

    [Fact]
    public void Dnl000_UnknownInstruction_IsReportedByLinter()
    {
        var d = Assert.Single(Lint("FROM mcr.microsoft.com/dotnet/sdk:8.0\nRUN dotnet restore\n    && dotnet publish -c Release\n"), x => x.RuleId == "DNL000");
        Assert.Equal(3, d.Line);
    }
}
