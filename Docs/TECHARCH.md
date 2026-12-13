# NetWatchr technical architecture

All dates in this file are UTC (YYYY-MM-DD).

## Stack

| Part | Choice |
|---|---|
| Runtime | .NET 10 (LTS), SDK pinned in `global.json` (`rollForward: latestFeature`) |
| UI | Avalonia 12 (Fluent theme, dark), CommunityToolkit.Mvvm, compiled bindings |
| CLI | Spectre.Console.Cli |
| Install and updates | Velopack, from this repo's GitHub releases (public, no token) |
| Tests | xunit.v3 on Microsoft.Testing.Platform, AwesomeAssertions, Avalonia.Headless, FakeTimeProvider |
| Secret scanning | gitleaks 8.30.1: pre-commit hook and CI over the full history |

Exact package versions: `Directory.Packages.props` (checked against nuget.org when set).

## Projects

| Project | Target | References | Holds |
|---|---|---|---|
| `NetWatchr.Core` | `net10.0` | nothing | update schedule, `DiagLog` + `LogRedactor`, presentation rules; later the session model and the telemetry protocol |
| `NetWatchr.Platform` | Windows TFM | Core, Velopack | `AppPaths`, `FileDiagSink`, `SingleInstance`, `VelopackUpdater` |
| `NetWatchr.App` | Windows TFM, `NetWatchr.exe` | Core, Platform, Avalonia | views and thin view models; `AppHost` wires the services |
| `NetWatchr.Cli` | `net10.0`, `netwatchr-cli.exe` | Core, Spectre.Console.Cli | commands for CI and headless runs |

Core is pure so its rules run in milliseconds with fakes (`CorePurityConventionTests`).

## Data

- `%APPDATA%\NetWatchr\App\` for the installed copy, `%APPDATA%\NetWatchr\Dev\` for every other run:
  `settings.json`, `logs\netwatchr.log` (UTC, rolls at 5 MB), and from M2 the recorded sessions.
- Never under `%LOCALAPPDATA%\NetWatchr` (Velopack's install folder).

## Updates

`UpdateService` (Core) checks 5 s after launch and hourly, downloads in the background, installs on quit, and
offers "Restart & install" in a banner. A copy that is not Velopack-installed is a dev copy: updates off.

## Release

`release.yml` on every push to main: reads `VersionPrefix`, skips `0.0.0` and versions already released,
refuses while the repo is private, tests, publishes win-x64 self-contained, packs with `vpk`, and creates the
GitHub release `v<version>`.

## The game side (M1, planned)

A development-build-only module in the Odd Acre template's shared tooling: each game process opens a
localhost WebSocket with a versioned JSON protocol and writes a session file into a machine-wide folder that
NetWatchr watches. Commands arrive only through the game's command table.
