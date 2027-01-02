# CLAUDE.md

All dates in this file are UTC (YYYY-MM-DD).

Guidance for working in this repo. `Docs/` holds the design, the architecture and the work plan (living
tracker and decisions log). This file is the quick orientation: read it first, and read **Privacy** before
touching anything.

## What this is

NetWatchr: the Windows app Odd Acre Studios uses to run and watch its networked games while building them.
It finds every game process started on the machine (development builds only), shows connections, round
trips, tick health and gameplay events, starts and stops servers and clients, changes settings live through
the same command table the game's F1 panel uses, and records sessions to disk. `netwatchr-cli` does the same
without a window, for CI and headless checks.

It is **.NET 10 + Avalonia 12**, set up like Matt's StreamWall (Klakr's layout, the standards of Updatr and
RingView), released with Velopack from this **public** repo. Unlike those apps it belongs to Odd Acre Studios:
the Odd Acre rules apply (UTC dates, US English from the shared word list, Matt makes every commit).

Status: **v0.26.0.** M0 to M5 done (repository and updates; the game side; the live view; the launcher; live controls; the CLI). Since then: check rules 9 and 10, Stop all, the dedicated server on Linux in a container (0.10.0), the CLI on Linux (0.11.0), a pump that can't stop silently plus a games list ordered by dragging (0.11.2), check rule 11, others see swings (0.12.0), a scan that can't take the app down (0.12.1), one Start for single player or multiplayer with a stale-build warning (0.13.0), a stop for an editor that hangs after building (0.13.1), no false "below its tick rate" for a server reading 59.8 (0.13.2), a game's own tooling namespace read from its assemblies (0.14.0), and playtest sessions kept in NetWatchr's data folder by game name, never in the game's project, with moved games found again (0.15.0), a session's logs written in its own folder, with a Folder button to open it (0.16.0), Matt's house look, Darkroom, with a side rail (0.17.0), and games found on their own by their `netwatchr.json`, which also turns on the check's gameplay rules (0.18.0), Unreal games beside Unity's (0.19.0), a process id reused within one session that no longer closes the app (0.19.1), and files left by killed games no longer showing as sessions (0.19.2), Unreal servers on Linux in a container too (0.20.0), and single player on a dedicated server for games that ask for it (0.21.0), memory and time limits on Unreal compiles (0.22.0), a memory limit on Unity builds (0.23.0), a kit that plays Unity games with real input (`drive`, 0.24.0), and the scripts every game had a copy of as commands (0.25.0), and a kit that plays Unreal games too, alone or several on a server (0.26.0). See `Docs/workplan.md` for each release, `Docs/PLAN.md` for where it is going and `Docs/HANDOFF.md` for where the work stands.

## Privacy (non-negotiable)

The repo is public, so anything committed is published.

- **No secrets, ever,** and nothing that identifies a person or a machine: no user folders
  (`C:\Users\<name>`; write `%USERPROFILE%`), no LAN addresses (use `127.0.0.1` or `192.0.2.x`), no real hosts
  outside the allowlist in `.gitleaks.toml` (use `example.invalid`), no email addresses
  (`someone@example.invalid`).
- `.gitleaks.toml` enforces this: the pre-commit hook (`git config core.hooksPath .githooks`, once per clone)
  scans the staged changes, and CI scans the whole history. `PublicRepositoryConventionTests` keep the rules,
  the hook and the scan from going missing. Never weaken an allowlist to get a commit through.
- Diagnostics go through typed `DiagLog` methods, which redact (`LogRedactor`); no free-form log strings
  elsewhere.
- **Commands reach a game only through its command table,** the one its F1 panel uses (Matt: "no back-door
  business, same restriction as the F1 menu"). The game side exists only in development builds and listens
  only on localhost.

## Commands

```bash
dotnet build NetWatchr.slnx
dotnet test --solution NetWatchr.slnx           # MTP runner (global.json); conventions, unit, headless UI, CLI
dotnet run --project Src/NetWatchr.App          # the app (a dev copy: %APPDATA%\NetWatchr\Dev, no updates)
dotnet run --project Src/NetWatchr.Cli -- version
dotnet run --project Src/NetWatchr.Cli -- sessions [--seconds 2] [--record <folder>] [--folder <sessions folder>]
dotnet run --project Src/NetWatchr.Cli -- games [root folder...]            # the games (Unity, Unreal or Godot projects with a netwatchr.json) found
dotnet run --project Src/NetWatchr.Cli -- build <game folder> [--release] [--only game|server|linux-client|package] [--cores N]   # or --il2cpp alone
dotnet run --project Src/NetWatchr.Cli -- run <game folder> [--build development|release] [--clients 2] [--headless]
    [--bot] [--latency MS] [--loss PERCENT] [--seconds 45] [--record <folder>]   # Claude: always --headless
dotnet run --project Src/NetWatchr.Cli -- command <process id or label> [name] [--arg name=value]...   # no name: list them
dotnet run --project Src/NetWatchr.Cli -- play <game folder> [--skip-build] [--il2cpp] [--fullscreen] [--seed N] [--headless] [--no-wait]
    # Claude: only --headless, then read player-headless.log among the game's playtests and stop it with app.quit
dotnet run --project Src/NetWatchr.Cli -- drive <game folder> ["steps"] [--file <steps file>] [--size WxH] [--release]
    [--players N] [--from <run folder>|last]   # --players: Unreal, on its Linux server, and steps begin with player1, player2, all or server
    # --stay keeps it up (run it in the background), then drive <game folder> "steps" --more, and --quit
    # one player where nobody sees or hears it: clicks, keys, waits, F1 commands, pictures on one sheet.
    # Only Unity and Unreal games with the kit (Docs/PLAN.md, "Driving a game"; the steps are in Kits/Unity/README.md).
    # Unreal: --package plays the packaged development game instead of the project with the engine; there is no --release
dotnet run --project Src/NetWatchr.Cli -- kit install|check <game folder>   # NetWatchr's kit inside a Unity or Unreal game
dotnet run --project Src/NetWatchr.Cli -- test <game folder> [--only edit|play] [--filter <names>] [--cores N]   # a game's checks, then its tests; no window
dotnet run --project Src/NetWatchr.Cli -- spelling <folder>                 # US English, in any project
dotnet run --project Src/NetWatchr.Cli -- architecture <game folder>        # its parts against architecture/modules.json
dotnet run --project Src/NetWatchr.Cli -- build-limits                      # that a compiler gone wrong is stopped here
dotnet run --project Src/NetWatchr.Cli -- hand-over give <game folder> --for check|release   # CI: a tested build, for another job
dotnet run --project Src/NetWatchr.Cli -- hand-over take <new folder> --for check|release --hash <build-hash>
dotnet run --project Src/NetWatchr.Cli -- bump <game folder> [--part patch|minor|major] [--to X.Y.Z]   # a game's version; commits nothing
dotnet run --project Src/NetWatchr.Cli -- release check <game folder>
dotnet run --project Src/NetWatchr.Cli -- release publish <game folder> --build <folder> [--dry-run]   # Claude: always --dry-run
    # release setup <game folder> --itch <user/game> is Matt's alone: it asks for a key
dotnet run --project Src/NetWatchr.Cli -- check <game folder> [--build development] [--clients 2] [--seconds 45] [--session <folder>]
dotnet run --project Src/NetWatchr.Cli -- run <game folder> [--build development|release] [--clients 2] [--headless] [--bot]
    [--latency MS] [--loss PERCENT] [--seconds 45] [--record <folder>]   # what Claude uses: headless, never a window
pwsh scripts/check-us-english.ps1               # the shared Odd Acre US-English check (CI runs it)
NETWATCHR_SHOTS=<folder> dotnet test --solution NetWatchr.slnx --filter-class NetWatchr.App.Tests.ScreenshotTests
                                                # the main screens as PNGs (headless), for a design review
./scripts/run.sh [Debug|Release] [app args]     # clean, build, run
./scripts/bump-version.sh [Major|Minor|Patch]   # edits Directory.Build.props only
./scripts/gen-icons.sh <art.png>                # regenerate Assets/icon.ico + icon.png (ImageMagick)
./scripts/pack.sh [folder]                      # the Velopack installer, locally (vpk 1.2.161)
```

**When the Unreal kit changes** (`Kits/Unreal`), build the CLI, then `kit install Tests/UnrealKit`, `build Tests/UnrealKit --only game` and `drive` it: a click that works, and one on each of Credits
(disabled), Covered, Behind and Twice, which has to fail. Then `build --only package` and `drive --package` (also `click "Alone"`, which starts the server in its folder), `--only game --release` (the build looks for the kit in it), and `--only server`.

**When the Unity kit changes** (`Kits/Unity`), build the CLI, then `kit install Tests/UnityKit`, `build Tests/UnityKit` and `drive` both of its
interfaces, and run its play tests (`Unity -batchmode -runTests -testPlatform PlayMode`, never `-nographics`). CI has no Unity. `test Tests/UnityKit` runs them too. After a fresh clone, first
run `-executeMethod OddAcre.KitGame.Editor.BuildScript.ImportFont` once. Unity makes the `.meta` files: a new kit file gets its own from the
test project's copy, and it is committed with the file.

Never start the app with a window to check it: the headless UI tests drive the real window.

## Layout

```
Src/NetWatchr.Core       pure logic: updates, DiagLog + LogRedactor, the telemetry protocol (Telemetry/), the session
                         model, flags and SessionMonitor (Sessions/), retention (Recording/), and how it all reads
                         (Presentation/: ProcessLine, SessionText), shared by the app and the CLI
Src/NetWatchr.Platform   Windows: AppPaths, FileDiagSink (UTC), SingleInstance, VelopackUpdater, SessionDirectory
                         (the sessions folder), TcpTelemetryConnector (loopback sockets), RecordingStore, ShellOpen
Src/NetWatchr.App        Avalonia app -> NetWatchr.exe (views and thin view models)
Src/NetWatchr.Cli        Spectre.Console.Cli -> netwatchr-cli.exe (CI and headless)
Kits/Unity, Kits/Unreal  the kit inside every game of that engine (README.md there); NetWatchr.Platform carries their files
Tests/UnityKit           the small Unity game the kit is tried on; its copy of the kit is ignored by git
Tests/UnrealKit          the small Unreal game `test`, `build` and the Unreal kit are tried on. Both have a test that fails when a filter names it
Tests/<project>.Tests    one test project per Src project (xunit.v3, AwesomeAssertions)
conventions/             the shared Odd Acre US-English word list (append only)
scripts/                 check-us-english.ps1 (shared, identical across Odd Acre repos), bump, pack, run, icons
Docs/                    DESIGN.md, TECHARCH.md, workplan.md, PLAN.md, HANDOFF.md
```

## Conventions

- **One logic, two presentations** (Matt, 2026-12-13). Everything NetWatchr does (finding sessions, reading a
  game's telemetry, launching and stopping processes, checks, recordings) lives once, in Core (pure) and Platform
  (Windows, processes, files, sockets). The App and the CLI only present it: if it's wrong, it's wrong in both; if
  it works in one, it works in the other. Nothing is duplicated between them.
- **C#, not PowerShell.** NetWatchr never wraps scripts as commands. PowerShell only where it's the only way to do
  something, and then as a PowerShell module with tests, called from Platform behind an interface. The old
  `play-net.ps1` and `net-check.ps1` (with its telemetry probe) were replaced by this C# logic in M3 and M5, not
  wrapped by it.
- ASCII only in everything authored (`AsciiConventionTests`), US English (`scripts/check-us-english.ps1`, the
  shared list; quoted third-party names are never "corrected").
- Core stays pure (`CorePurityConventionTests`): no packages, no project references, no native calls.
- MVVM with CommunityToolkit (`[ObservableProperty]`, `[RelayCommand]`), compiled bindings; what the UI says
  comes from Core, so it is tested without a window.
- `TimeProvider` everywhere time matters; `FakeTimeProvider` in tests.
- Dates and times written anywhere (logs, recordings, docs) are UTC.
- Package versions live in `Directory.Packages.props`, checked against nuget.org before every bump; stay on
  the .NET 10 line.
- Update `Docs/` in the same change.

## Gotchas

- Data never lives under `%LOCALAPPDATA%\NetWatchr`: that is Velopack's install folder (`AppPathsTests`).
- `netwatchr-cli.exe`, not `netwatchr.exe`: Windows file names ignore case, and the app is `NetWatchr.exe`.
- Shell heredocs can eat backslashes in regexes; write regex-heavy files with an editor, then test them.
- **Test what's clicked by clicking it** (`UiHarness.Click`: a real mouse press and release). Setting a view model's
  property skips the control's own handling: the M4 playtest's crash (a session heading rebuilt the ListBox's rows
  while the ListBox was still handling the click that selected it) passed a test that set the selection in code.
  Project-wide, for every test (Matt, 2026-12-14): a UI test drives a feature through the real controls (clicks,
  keys); calling a view model's command or setting its properties is only for setup and teardown. Older tests that
  do it for the step under test are converted when they're next touched.
- **Never change a list's items while it's handling a selection.** Act from a button's command instead.

- **The playtests folder isn't only NetWatchr's.** Games keep their own test results there. Delete only folders named for a
  session's start (`PlayRules.StartedAt`). The dev copy and the CLI share the installed app's folder; tests use their own.

## Release

`./scripts/bump-version.sh`, commit, push: once the secret scan and tests pass, `ci.yml` publishes `v<version>` with the
Velopack installer if that release does not exist yet. `0.0.0` never releases, and a private repo refuses to release.

## Commits

Matt makes every commit. Stage the work and hand him one line: `git commit -m "..."`, imperative, about 50-72
characters, no body, no trailers.
