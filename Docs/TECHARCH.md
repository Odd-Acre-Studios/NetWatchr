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

`ci.yml`'s last job, on `main` once the secret scan and tests have passed: reads `VersionPrefix`, skips `0.0.0` and
versions already released, refuses while the repo is private, publishes win-x64 self-contained, packs with `vpk`, and creates the
GitHub release `v<version>`.

## The game side (in every Odd Acre game, from the game template)

The game's `<tooling>.Telemetry` assembly (Firefly Row: `OddAcre.FireflyRow.Tooling.Telemetry`; the template
`unity-game-template`: `OddAcre.Template.Tooling.Telemetry`), compiled only into the editor and development builds
(its define constraint; `build` fails a release that contains it). The composition root starts
one `TelemetryHub` per process (server, each client, a host).

NetWatchr reads the tooling namespace from the game's `netwatchr.json` (`tooling`), else from its assembly
definitions: the one named `<tooling>.Telemetry` under `Assets/` (`GameProjectReader.ToolingOf`), else the
template's `OddAcre.Template.Tooling`. Builds run `<tooling>.Editor.BuildScript`.

**A game's manifest (0.18.0).** `netwatchr.json` at the project's root (`GameManifest`), every field optional:
`checks` (the gameplay rules of the network check the game turns on: `same-world`, `confirmed`, `own-inventory`,
`no-flip-flops`, `own-belongings`, `bound-items`, `others-see-swings`; rules 1, 2, 7 and 8 always run), `tooling`,
`window` (`width`, `height` of a watched player), `dotnetTests` (folders with plain .NET tests, for `test`), `developmentOnly` (names in the game's code that no release may hold), `singlePlayer` (`"server"`: see Single player), and, for Unreal, `builtInServer` (`true`: the packaged Windows game carries the server it starts for playing alone). A mistake in it (an unknown rule) makes the game unusable with
the reason shown, never a rule silently skipped. Having one is what makes a project a game to `GameDiscovery`: the
games folder and the apps folder in the settings are looked in at start and on Refresh; games Matt hid
(`HiddenGames`, saved as `removedGames`, its older name) keep their place and show only under the Hidden and All filters
(`GameFilter`).

- **Finding a process:** it writes `%LOCALAPPDATA%\OddAcre\Telemetry\Sessions\<pid>.json` (protocol, pid, port,
  product, version, role, label, start time, its log folder) and deletes it when it stops. NetWatchr watches that
  folder; a file whose process has gone is a session that ended without cleaning up.
- **The socket:** TCP on the loopback address only, a port the system picks, UTF-8, one JSON object per line.
  Out: `hello` (identity and the command table, first), `event` (every PlayLog event), `sample` (four a second: fps,
  worst frame, named gauges, connections with round trips), `result` (to the watcher that sent a command), `request` (to all the others: which command ran, with what, and whether it did;
  NetWatchr shows it as the event `command.asked`). Events from before anybody connected go to the first watcher, right after the hello. In: only
  `{"type":"command","requestId":..,"name":..,"args":{"node":..,"choice":..}}`, run on the main thread only if the name
  is in the command table; anything else is answered `ran: false` with why. Every line carries `t` (seconds since the
  process's session started) and `utc`.
- **Split logs:** the same lines in the process's own folder: `play.jsonl`, `connections.jsonl` (`net.*`),
  `commands.jsonl` (`command.*` and every request), `metrics.jsonl` (samples, `frame.*`), `problems.jsonl` (Unity's
  warnings and errors), `session.json`. `play-net.ps1` puts them in the playtest's folder (`server/`, `client1/`, ...).
- **Proof:** the template's EditMode tests (`TelemetryHubTests`), a game's PlayMode test (a host's API answers
  and refuses outside the table), and the network check in CI (a probe reads all three processes' sockets
  and tries commands; the split logs are checked).

## The live view (M2)

One `SessionMonitor` (Core) does everything, pumped from one thread: the app's UI timer (ten times a second) or
the CLI's loop. Each second it scans the sessions folder (`ISessionDirectory`: `SessionDirectory`, skipping files whose
process has gone) and connects to new processes (`ITelemetryConnector`: `TcpTelemetryConnector`, loopback only, a
reader thread per socket queueing lines). Every pump it parses what arrived (`TelemetryParser`), updates each
`ProcessState` (hello, the last minute of samples, the last 1,000 events, flags), records it (`IRecordingStore`), and
settles stopped processes: a closed socket waits two seconds for the process to unregister, then it's `Ended`
(unregistered) or `Lost` (its file left behind: crashed or killed); a socket that dropped while the process runs is
reconnected. Processes of one product running together are one `SessionGroup`, recorded as one.

- **Flags** (`ProcessState`, thresholds in `HealthRules`): a round trip of at least 150 ms and twice the connection's
  median; a server under 60 fps or a client under 30 (after 5 s of warm-up); a frame of 250 ms or more; every Unity
  warning and error; disconnects and network failures; a lost process. The same flag within 10 s is shown once.
- **How it reads** (`Presentation/`): `ProcessLine` (status, tone, round trip, frame rate, players) and `SessionText`
  (events like the game's `[play]` lines, flags with their UTC time), the same in the app and the CLI.
- **Recordings** (`RecordingStore`): `%APPDATA%\NetWatchr\<App|Dev>\recordings\<yyyyMMdd-HHmmss>Z-<product>\`, a
  folder per process, a file per kind (as the game splits them, `LogKinds`), `summary.json` (processes and flags)
  when the session ends; written line by line and shared for reading. `RecordingRetention` keeps the newest 50 or
  2 GB, never a pinned one (a `pinned` file in it) or the live one.
- **A limit:** NetWatchr sees what a process reports after it connects. The game's own split logs hold everything;
  the launcher (M3) connects from a process's first second.

## Settings

`AppSettings` (Core) in `settings.json` (`SettingsStore`, written whole and atomically): the games and apps folders
(`GamesFolder`, `AppsFolder`, chosen on the Settings page), the games found and their order, the launch choices, the main
window's placement and the process list's width. Placement is StreamWall's (`WindowPlacementRules`: back where it was if its title bar is
still on a monitor, else centered on the primary; maximized keeps its normal bounds), saved half a second after a move
or resize stops, and on close. A value out of range falls back to its default. A file that can't be
read is moved to `settings.json.unreadable-<UTC time>` and the window says so; one that can't be moved is never saved over.

Lists of lines (events, flags) read oldest first and follow the newest at the bottom, like a console; scrolled up to
read, a list holds its place until scrolled back down (Matt, 2026-12-13).

## The launcher (M3)

All in Core, behind interfaces Platform implements; the app's Games page and the CLI's `build` and `run` present it.

- **Games** (`GameProject`, `GameProjectReader`; `GameProjectLoader` reads the files): product, company, version
  (`bundleVersion`), Unity version (`ProjectVersion.txt`) and whether it uses Unity Netcode, from the project itself.
  They are found in the two folders the settings name. `GameDiscovery.IsGone` tells a deleted folder, which is dropped,
  from one on a drive that isn't connected, which stays.
- **Godot games** (`GodotProjectReader`, 2027-01-01): read from `project.godot` and listed. `GameProject.Unsupported` says
  why one can't be built or started yet; the app turns its buttons off and the CLI refuses with the same sentence.
- **Builds** (`GameBuilder`; `UnityWorkspace`): one method of the game's build script for each kind (`GameBuilder.Method`), in batch mode, each with
  its own log in `Logs/`. The editor is found as the Unity Hub keeps them (`UNITY_ROOT`, the Hub's editors-folder setting, its default folder).
  `UnityRunner` runs it, as it does for `test`: a crash of Unity or one of its tools is retried up to twice (for Burst's, IN-163542, with
  `Library/BurstCache` cleared), its log kept in `Logs/unity-crashes/`, and `ProjectSettings.asset` and the render pipeline's global settings are put
  back after every run; a player whose settings have Burst off is built with it off in the editor too. The editor runs within `EditorLimits`
  (0.23.0): 40 GB for each process, not run again when it reaches that, its log kept in `Logs/memory-stops/`.
- **What came out is looked at** (`UnityBuildCheck`, 2027-01-02): the log's `Build succeeded: ` line and the program, named for the product; NetWatchr's telemetry (`TelemetryTrace`:
  found in the code by the option every telemetry reads, `telemetrySessions`, or by a kit's name, so whatever a game called its own; IL2CPP and Unreal programs too),
  and every name in the manifest's `developmentOnly`, in development builds and in no release (the names are searched for in the assemblies, or in
  IL2CPP's metadata); and, in a game whose `architecture/modules.json` declares a `composition-server` or `composition-client`, each part only where it belongs, the
  server beside the Windows game (`Build/Win64/Server`) included. A development server may lack a `developmentOnly` name; the development game may not.
- **A build server** (`UnityLibrary`): each of Unity's targets keeps its own Library. The one in use is `Library`; the other waits as `Library-Win64` or
  `Library-Linux64`, which ignore themselves in git. `Library/netwatchr-target.txt` says which it is. A Unity run is stopped after 30 minutes.
- **Unreal games** (`UnrealProjectReader`, `UnrealRules`, `UnrealBuilder`; `UnrealEngines` in Platform): beside
  Unity's code, not mixed into it; `GameProject.Engine` says which applies. The project is the folder's `.uproject`, its
  name and version `Config/DefaultGame.ini`'s, and its engine the one its `EngineAssociation` names (`UE_ROOT`, then
  the launcher's and the registered engines). Building is `Build.bat <Name>Editor Win64 Development`, logged to the
  game's `Logs/build-Win64-Unreal.log`; a build that worked leaves `Binaries/Win64/netwatchr-build.txt`, and the build
  is stale when any source is newer. It compiles within `CompileLimits` (0.22.0): `LimitedProcess` runs it in a Windows job
  where each process may commit 16 GB, all of it ends after 30 minutes or with NetWatchr, and it runs once more only if the
  compiler itself broke. `UnrealPackager` makes what runs without the editor: the Linux server in `Build/LinuxServer`, the packaged Windows game in
  `Build/WindowsClient` (development) or `Build/Release` (Shipping). The installed engine prepares the content while the code compiles (at most 2 hours; one after the other on a build server, which has 16 GB), then `RunUAT`
  puts them together (at most 10 minutes, tried twice). Servers, and games whose target is `TargetType.Client`, are compiled by an engine made from source (`UE_SOURCE`,
  or `<engine>_Source`); Linux also needs Epic's compiler (`LINUX_MULTIARCH_ROOT`, or `LinuxToolchain` beside the engines). The result is looked at before it replaces
  the last one: a program, every map of `Content/World/Maps`, no telemetry in a release, no Windows server that nobody asked for. A networked server is a Linux one. A game whose manifest
  says `builtInServer` gets its one Server target for Windows too, compiled the same way, in `Server/` of its own folder: the game starts it, on loopback only, and it closes with the game. A server that nothing changed for isn't built again (`built.txt`).
  `UnrealEditor <uproject> -game` is a player. The server runs in a container as a Unity game's does, never as a
  Windows process: not as root (Unreal refuses to), each build copied once into a Docker volume (it starts in 3 seconds from there, in 80
  from a mounted Windows folder), the project's `Saved` mounted so saves stay there, its ports open to
  this machine only. Clients wait until it registers (it does once it accepts players). Latency and loss are Unreal's own `PktLag`/`PktLoss` options, half each way. The editor's Python
  and AI tool server are left out: a game needs neither, and each tool server wants the same port.
- **What an Unreal game does itself:** the same telemetry protocol and split logs, `[play]` lines in its log, and in
  single player its own background server, the same game started again unseen on a free loopback port, which quits
  when the game's process has gone.
- **Launching** (`Launcher`, `LaunchRules`; `ProcessHost`, `WindowArranger`): a server (headless), two seconds, then
  the clients, with `play-net.ps1`'s arguments (labels, logs and split telemetry logs in the game's
  session folder `<playtests>/<UTC>-net/`, each client told it with `-session`, Netcode's simulator on at zero, bots, latency, loss). Client windows are tiled on the
  chosen monitor (side by side up to three, then a grid, 16:9 at most) and moved there with Win32 once they appear;
  Unity can't place its own. Stopping asks with `app.quit` through the monitor's telemetry connection and kills only
  a process still running thirty seconds later; restarting starts the same command line in the same place.
- **One thread:** the CLI runs the monitor, launcher and builder on one thread (`CliLoop`), as the app does on its UI
  thread.

## Live controls (M4)

- **The game describes its commands** in its hello: each command's place (`runsOn`: `server`, through the asking
  player; `here`, in the process it's sent to) and its whole-number arguments (name, label, min, max, default). The
  template's hub refuses an argument a command doesn't declare or one out of range, and fills the others with their
  defaults; the game runs it as F1 would.
- **NetWatchr builds its controls from that** (`CommandInfo`, `ArgumentInfo`): the Sessions page's Commands tab shows
  the selected process's table, a number box per argument; `SessionMonitor.SendCommand` sends only a command the
  process offers, with a request id whose answer (`CommandResult`) the process's state keeps (`ProcessState.Results`).
  The CLI's `command` does the same, and names a value out of range instead of sending it.
- **Restarts:** what applies only when a process starts (clients, bots, headless, the build) is changed with the Games
  page's Relaunch (stop everything launched, then launch with the page's settings).

Controls (v0.4.1, template `modules-v81`): each argument says how it's shown: a choice (`options`, a name per value)
is a row of buttons, and a command whose one argument is a choice runs on a click; a range with a `step` or `presets`
is a slider that snaps to its step, with the presets as buttons and a box for any exact value; anything else (an id)
is a number box. Every control follows the game's current value from each sample's `settings`, unless Matt has
changed it and not yet run it.

## The CLI for CI (M5)

- **`check`** (`NetworkCheck`, `LiveProbe`; `SessionReader`): the network check. It launches a headless server and
  bot clients through the same `Launcher`, asks each process (`LiveProbe`: a command outside its table, then
  stats.clear), lets the session run, stops everything with app.quit, then judges the session folder's split logs and
  Unity logs with the ten rules (the ninth, own belongings, since 0.7.0; the tenth, Bound items, since 0.9.0). `--session` judges a saved folder (the live rule skipped). In GitHub Actions a
  failure copies the session to `RUNNER_TEMP/network-check` for upload and prints an `::error`.
- **Shipping:** `ci.yml`'s release job publishes `netwatchr-cli.exe` beside `NetWatchr.exe` (the installed copy has both) and
  attaches `netwatchr-cli-win-x64.zip` (self-contained) to the release.

## Checks of a project (2027-01-02)

`spelling <folder>`, `architecture <folder>` and `build-limits`. They replace scripts that every game had a copy of. Each prints what it found, then `FAIL:` and exit
code 1, or one line with OK and 0. A check that can't run, or finds nothing to read, fails. `ProjectChecks` (Platform) asks git for the files it has or would add
and reads them; it writes nothing. The rules are in Core:

- `SpellingCheck`: whole words of `conventions/us-english-words.txt`, which the program carries, in every kind of text file a game or app has.
  `ThirdParty/` folders, the list itself and the root's `CLAUDE.md` are left out.
- `ArchitectureCheck`: the game's assemblies (Unity) or `Build.cs` files (Unreal) against its `architecture/modules.json`. What a role may use is
  decided here and is the same for every game. Rules are either modules that know only Contracts (`module`) or layers (`rules`, `gameplay`), never both
  in one game. A game that declares `composition-server` and `composition-client` is also kept from using anything with a display in what the server runs.
  Assemblies in `Packages/` and `ThirdParty/` are free, unless they carry the game's own name.
- `BuildLimitsCheck` (Platform): real programs that go wrong, run through the same code as an Unreal build (`CompileLimits.RunAsync`, `LimitedProcess`): one wants
  24 GB, `cl.exe` gets code that never ends, one hangs. It needs Windows, Visual Studio's C++ tools, and no game.

`test <folder> [--only edit|play] [--filter <names>]` runs a game's checks (`ProjectChecks.BeforeTests`), its `dotnetTests`, and its engine's tests, and stops at the first
part that fails. With `--only` or `--filter` the .NET tests are left out. `GameTester` (Core) decides, `TestReport` reads what the engine wrote.

- Unity: Edit Mode without drawing, then Play Mode drawing in batch mode, which shows no window. Results in `TestResults/<kind>.xml`, logs in `Logs/test-<kind>.log`. Unity
  often hangs once its tests are done, so it is stopped 5 seconds after its log says that they are.
- Unreal: a development build of the editor, then the automation tests whose names start with the project's. Report and log in `TestResults/unit/`.
- The old results are deleted first, so that they are never read for new ones. A project that is open in another Unity (`Temp/UnityLockfile` is held) is refused.
- On GitHub Actions nothing draws, a run is stopped after 30 minutes, and `BuildServer` puts the engine's log on the page, folded.

## Releasing a game from CI (2027-01-02)

- **`hand-over give|take`** (`Handover` in Core, `Handovers` in Platform): a tested build goes to another job through the folder the runners share (`CI_HANDOFF`), as
  `<owner_repo>/<run id>-check` or `-release`: the files, and a list of their SHA-256. The hash of that list travels through CI itself (`build-hash` in the step's outputs), so nothing
  in the folder can change unseen. `take` checks its own copy, since that is what gets used. Links aren't followed.
- **`bump`** (`VersionBump`, `ProjectVersions`): changes one line, `bundleVersion` or `ProjectVersion`, byte for byte. Which versions are released is asked at `origin`: the tags `v<version>`.
- **`release check|publish|setup`** (`ReleaseRules`, `Releases`): `check` writes `version` and `release` to the step's outputs. `publish` runs only in CI on `main`. It looks at everything
  before it sends anything, runs butler, then tags the commit at `origin`. Without a tag the next run tries again. The key goes from CI's secret to butler in the environment, and from `setup`
  to `gh` on its input: never on a command line, in a log or in a file.

## Single player (M5 part 2)

`PlaySession` (Core), with `PlayRecords` (Platform) and the CLI's `play` and the app's Play: what the template's
`play.ps1` did. The player starts in a 1600x900 window (or full screen; `-seed N` replays a session's rolls); Unity's
`Player.log` (`%USERPROFILE%\AppData\LocalLow\<company>\<product>`) is followed as it grows (a shorter file is a new
run), and its `[play]` lines and anything that looks like an error are shown and written to the session's own
folder, `<playtests>/<UTC>/session.log`, under a header (repository, commit, version, backend); the game is told the
folder with `-session` (it saves its screenshots there) and writes its log there (`-logFile <session>/player.log`; a
networked game's background server writes `server.log` beside it), so everything of a session is in one place while it
runs, and the newest 20 single-player sessions of a game are kept. Each session's heading has a Folder button that opens it. Headless
(`--headless`) only starts it, logging to `<playtests>/player-headless.log`.

**On a server** (0.21.0; Matt, 2026-12-27). A game that is only ever played on a server says `"singlePlayer": "server"` in
its `netwatchr.json`. Single player is then its dedicated server and one client (`Launcher.PlayAsync`), started as
multiplayer starts them, with the client in the game's own window size; the server is asked to quit once the game has
closed. It is refused while any server container of the game runs, since both would save the same world. The game needs no
code of its own for it. Without that line, the game is started by itself, as above.

**Driving** (2027-01-01; the CLI's `drive`). `DriveScript` (Core) reads the steps, `DriveSession` (Core) starts the game and does
them, `DrivePictures` (Platform, SkiaSharp) checks that a picture is finished and makes the sheet from `ContactSheet`'s layout.
What a player does is a `HandsStep`, which the kit in a game does (`KitInfo.Request`, one `hands` line on the telemetry socket,
answered when it is done). A game without the kit is refused. Other steps go through the
game's F1 table like `command`; `{run}` in an argument is the run's folder. A Unity game (`UnityRules`) gets a window on a hidden Windows
desktop (`LimitedProcess.StartUnseen`) and `-netwatchrRun`, which switches on the kit's hands, pictures and silence, and `-saveFolder`,
which the game obeys and reports back in its `hello`.
Everything of a run is in `<playtests>/<UTC>-drive/`: the logs, `saves/`, `shots/` and `sheet.png`. A Windows job ends the game if NetWatchr is killed; processes the game started itself are left
out of it, so a hidden server can save and close. `WindowMemory` puts back what Unity wrote to the registry about the game's window. `PlaytestCleanup.PruneDrives` keeps the newest 20 driven runs of a game.

**Players on a server** (2027-01-02; `drive --players`, Unreal). `DriveSession` starts `UnrealRules.DrivenServer` in its container, waits until it can be joined, and starts one game after another.
Each has a home in the run's folder (`DriveRules.HomeOf`), the server's is mounted. The container reads the input NetWatchr keeps open and quits when that ends, so none is left when NetWatchr is killed.
It is named `-driven-`, not `-server-`, so it is no reason to refuse a session. `EarlierRun` (Platform; `--from`) copies saves and settings of an earlier run into the new one before the games start.

**Builds that wait** (2027-01-02). Unreal's build tool does one thing at a time for each engine and says nothing while it waits. `BuildTurns` (Core) asks for a turn before each compile: `BuildLocks`
(Platform) holds a file of NetWatchr's own in the temp folder that says who builds since when, and looks at the one Unreal's `Build.bat` holds, for builds that NetWatchr didn't start. Waiting no longer counts
toward a compile's time limit. `--cores` is `-MaxParallelActions` for Unreal's build tool, and for everything else a limit of the Windows job on processor time.

**A game that stays up** (2027-01-02; `drive --stay`, `--more`, `--quit`). The command that started the game owns it to its end: its job, its saves, its pictures. Later commands hand
it steps through `DriveDesk` (Platform), a named pipe only this user can open, named for the game's folder and `--name`. `DriveSession` takes them one at a time (`IDriveOrders`), on the
same thread and with the same memory of events. The pipe ends with the command, so there is no file that can be left behind and name a game that is gone.

**Playing a release** (2027-01-02; `drive --release`). `ReleaseCopy` (Platform) mirrors the release into the run's folder, compiles the kit with the C# compiler of the game's own Unity against the
copy's own assemblies (`NETWATCHR_ATTACHED`), and adds it to `ScriptingAssemblies.json` and `RuntimeInitializeOnLoads.json` (`ReleasePlay`, Core). `PlayersSaves` watches the player's own saves.

**Options by name** (2027-01-02). `CommandInfo.Read` turns what somebody wrote into the numbers a game takes, for `drive` and `command`. Games send their options' names in the hello already. An
argument with more than 24 of them is a number box in the app, not buttons.

**The Unreal kit** (2027-01-02; `Kits/Unreal/OddAcreNetWatchr`, guide in `Kits/Unreal/README.md`). One plugin, which `KitFiles` carries and installs like Unity's. `GameKit` starts
`TelemetryHub` (the socket and the files) and, outside a server, queues the steps for `KitSteps`, which calls `Hands`. A step is a C++20 coroutine (`Motion`) that goes on once a frame, after
Slate has painted. `UnrealRules.Driven` starts the game with `-RenderOffScreen`: Unreal then has a "null" application, with no window and a pointer that is a number in its memory. `Hands`
refuses in any other, and gives Slate the same events that Unreal's Windows code would. `Words` listens to `FSlateDebugging` while the game paints, so it knows every text and plain box on the screen with its
place and order; `LocateWindowUnderMouse` says what a click would reach. `press` reads the keys from Enhanced Input. `UnrealPackager` looks for the plugin's name in every program it makes:
a release that has it fails, and so does a development game that should have it. `Tests/UnrealKit` is the game it is tried on, by hand, as CI has no Unreal.

**The Unity kit** (2027-01-02; `Kits/Unity/com.oddacre.netwatchr`, guide in `Kits/Unity/README.md`). `NetWatchr.Platform` carries its files as
resources and `KitFiles` installs and checks them in a game. A game that has it is checked for `OddAcre.NetWatchr.Kit` in its development builds and
against it in its releases, instead of for its own telemetry assembly (`GameProject.TelemetryAssembly`). `Tests/UnityKit` is the
Unity project it is tried on. It isn't part of `dotnet test` or CI, which have no Unity: run it when the kit changes (`CLAUDE.md`).

**How much is kept** (2027-01-01): `PlaytestCleanup` (Platform) deletes the oldest sessions past 2 GB for all games
together (`PlaytestRetention`, Core), single player's and multiplayer's alike, but never one from the last day or one with a
`pinned` file. It touches only folders named for a session's start (`PlayRules.StartedAt`), since games keep their own test
results beside them. A folder is renamed before it's deleted: Windows refuses that while a file in it is open, so a session
in use is never half deleted. The app runs it at start and hourly, the CLI before `play`, `run` and `check`.

**Where sessions live** (0.15.0; Matt, 2026-12-20: "I should be able to blow away the repo, reclone it somewhere else on
the machine, and NetWatchr shouldn't even notice"): `<playtests>` is NetWatchr's data folder,
`%APPDATA%\NetWatchr\App\playtests\<product>\` (`AppPaths.Playtests`; `NETWATCHR_PLAYTESTS` puts it elsewhere, as
CI does), never the game's project folder. The app, its dev copy and the CLI share it. Loading a game moves any sessions
an older NetWatchr kept in `<project>/Logs/playtests` there, once (`PlaytestMigration`). The settings remember each
game folder's product name (`GameNames`), so when a game's folder is gone and Refresh finds it in a new one, it takes its
old place in the list.
