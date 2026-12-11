# dockerfile-dotnet-lint

A Dockerfile linter written specifically for .NET images. It catches the mistakes generic linters miss in ASP.NET
containers: the SDK image left in the final stage, missing non-root users, restore-cache-busting `COPY` order,
floating or unpinned `mcr.microsoft.com` tags, and base image versions that do not match your `csproj`.

## Why

Generic Dockerfile linters know nothing about `dotnet restore`, `TargetFramework`, chiseled images or the fact that
Kestrel moved from port 80 to 8080 in .NET 8. This tool parses the Dockerfile (multi-stage, `ARG` scoping, line
continuations, `# escape=`) and reads the referenced project files, so rules can reason about the actual app.
No Docker daemon is needed.

## Install

```bash
dotnet tool install --global DockerfileDotnetLint
```

Or build from source:

```bash
dotnet build
dotnet run --project src/dockerfile-dotnet-lint -- check Dockerfile
```

## Quick start

```bash
dockerfile-dotnet-lint check Dockerfile
dockerfile-dotnet-lint check Dockerfile --project src/Api/Api.csproj --format sarif > results.sarif
dockerfile-dotnet-lint explain DNL003
dockerfile-dotnet-lint rules
```

Without `--project`, project files copied by `COPY src/Api/Api.csproj ...` are discovered relative to the Dockerfile
directory. Exit codes: `0` clean, `1` findings at or above `--fail-on` (default `warning`), `2` usage or I/O error, `3` internal error (please report it).

```
Dockerfile:1: error DNL001: Final stage '#0' is based on mcr.microsoft.com/dotnet/sdk:latest; ...
Dockerfile:3: warning DNL003: COPY on line 3 copies the whole context before 'dotnet restore' on line 4; ...
```

## Rules

| Id | Severity | Rule |
|----|----------|------|
| DNL001 | error | Final stage uses the .NET SDK image |
| DNL002 | error | Base image version does not match the csproj target framework |
| DNL003 | warning | `COPY .` before `dotnet restore` busts the restore cache |
| DNL004 | warning | Final stage has no `USER` instruction (chiseled images exempt) |
| DNL005 | error | Final stage runs as root |
| DNL006 | info | `mcr.microsoft.com` image not pinned by digest |
| DNL007 | warning | Floating tag (`latest`, `lts`, `stable`, none; also `COPY --from` images) |
| DNL008 | info | Missing `DOTNET_EnableDiagnostics=0` hardening |
| DNL009 | error | `HEALTHCHECK` uses curl/wget in a chiseled image |
| DNL010 | warning | `ASPNETCORE_URLS`/`ASPNETCORE_HTTP_PORTS` port not in `EXPOSE` |
| DNL011 | info | Self-contained app should use `runtime-deps` |
| DNL012 | info | `ADD` used where `COPY` would do |

`DNL000` reports parse problems (instructions before `FROM`, unterminated continuations).

## Roadmap

- Inline suppressions (`# dnl-disable DNL006`) and a config file for severities
- Heredoc (`RUN <<EOF`) support in the parser
- `Directory.Build.props` and `global.json` awareness for TFM and SDK version
- Rules for `dotnet publish` flags (`--no-restore`, `-c Release`), `packages.lock.json` and `--locked-mode`
- Build args from the command line (`--build-arg`) for `FROM` resolution
- Linting multiple Dockerfiles and `docker-compose` references in one run

## License

MIT, see [LICENSE](LICENSE).
