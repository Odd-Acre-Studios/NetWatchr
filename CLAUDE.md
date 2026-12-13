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

Status: **v0.1.1.** M0 done (repository, updates, releases; the update path proven 2026-12-13). Next: M1, the game side. See `Docs/workplan.md`.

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
pwsh scripts/check-us-english.ps1               # the shared Odd Acre US-English check (CI runs it)
./scripts/run.sh [Debug|Release] [app args]     # clean, build, run
./scripts/bump-version.sh [Major|Minor|Patch]   # edits Directory.Build.props only
./scripts/gen-icons.sh <art.png>                # regenerate Assets/icon.ico + icon.png (ImageMagick)
./scripts/pack.sh [folder]                      # the Velopack installer, locally (vpk 1.2.161)
```

Never start the app with a window to check it: the headless UI tests drive the real window.

## Layout

```
Src/NetWatchr.Core       pure logic: updates, DiagLog + LogRedactor, presentation rules (no packages, no I/O)
Src/NetWatchr.Platform   Windows: AppPaths, FileDiagSink (UTC), SingleInstance, VelopackUpdater
Src/NetWatchr.App        Avalonia app -> NetWatchr.exe (views and thin view models)
Src/NetWatchr.Cli        Spectre.Console.Cli -> netwatchr-cli.exe (CI and headless)
Tests/<project>.Tests    one test project per Src project (xunit.v3, AwesomeAssertions)
conventions/             the shared Odd Acre US-English word list (append only)
scripts/                 check-us-english.ps1 (shared, identical across Odd Acre repos), bump, pack, run, icons
Docs/                    DESIGN.md, TECHARCH.md, workplan.md
```

## Conventions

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

## Release

`./scripts/bump-version.sh`, commit, push: `release.yml` publishes `v<version>` with the Velopack installer
if that release does not exist yet. `0.0.0` never releases, and a private repo refuses to release.

## Commits

Matt makes every commit. Stage the work and hand him one line: `git commit -m "..."`, imperative, about 50-72
characters, no body, no trailers.
