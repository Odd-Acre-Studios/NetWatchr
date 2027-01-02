# NetWatchr plan: every project, on every computer

Agreed with Matt 2027-01-01. All dates in this file are UTC (YYYY-MM-DD). Copied into this repo the same day and corrected
against the code (v0.23.0); `workplan.md` says which step is being worked on.

NetWatchr's own CLI is the one way to build, test and run any project. The app is a window on the same code. No second
build tool.

## Before step 1 (v0.23.0)

- CLI commands: `version`, `sessions`, `games`, `build`, `run`, `play`, `check`, `command`.
- The CLI is released for Windows and Linux, not for the Mac. Where it isn't on Windows, `run` and `check`
  (`GameCommands.cs`, `CheckCommand.cs`) assume Linux: their clients are the game's Linux build in containers.
  `GamePlatform.cs` makes no such guess; off Windows it only runs builds without the memory and time limits.
- `build` makes the Windows player, and for a networked game's development build its Linux dedicated server too. Nothing
  makes a Mac player. A game's own CI makes the Linux client that `check` uses on Linux.
- Only Unity and Unreal projects with a `netwatchr.json` are found. The app runs only on Windows.
- Windows-only code sits in three files: `LimitedProcess.cs`, `UnrealEngines.cs`, `WindowArranger.cs`.
- Results and errors both go to stdout, and every failure exits with 1.
- CI tests on Windows only. The Linux CLI is published, not tested.

## Steps, each useful by itself

1. **Folders.** (Done 2027-01-01, 0.24.0; `workplan.md` has the choices made.) One games folder and one apps folder in the settings; Refresh finds everything; no "Add folder...". Godot
   too. Drop folders that are gone. A limit for playtest recordings (3 GB on 2027-01-01).
2. **CLI for every target.** `netwatchr build <project> --target windows|mac|linux|linux-server`, plus `setup`, `test` and
   `run`. Released for Windows, Linux and Mac. (`run` already means a server and clients of a game, which CI uses: settle
   what it means for an app before changing it. The program is `netwatchr-cli`, since `NetWatchr.exe` is the app.)
3. **Apps and websites.** `netwatchr.json` says what kind of project it is, its commands, and which targets it has.
   NetWatchr calls an app's or website's own scripts, so it never needs to know how it is built. Games are different: see
   "Scripts every game has a copy of". (Today the file only
   describes games: `checks`, `tooling`, `window`, `singlePlayer`. No app has one yet.)
4. **The app on a Mac, then Linux.** Arranging windows side by side may stay Windows-only.
5. **Drive a game.** (Started 2027-01-01, before step 2, because Matt asked for it.) `netwatchr-cli drive` plays a game by a
   list of steps where nobody sees or hears it, and puts its pictures on one sheet. See "Driving a game" below.

## Driving a game

Matt, 2027-01-01: one tool for every game, in C#, with no Python. It replaces every script in the games that starts, drives,
tests by playing or photographs one. Each game's own session deletes its scripts, once NetWatchr gives the same result.
Nothing in the games changes before that. This repo is public, so the games are only called by engine and number here.

**How it works.** A step is a click, a key, a wait, a picture or a command from the game's F1 table. What belongs to one
game's content (places, enemies, gear) stays in its F1 commands.

**Real input is the normal way, for every engine** (Matt's standard, 2027-01-01): a test presses the actual button, as the
device sends it, never the method behind it. F1 commands are for setting up. It stays headless: devices that exist only
inside the engine, or a hidden Windows desktop. Never Matt's own mouse or keyboard, no window on the screen, no sound. If
an engine can't do both, tell Matt instead of dropping one. Piece A didn't meet this: the first Unreal game's
`screen.click` went straight to the widget. That was taken out before 0.24.0. Since B2 (0.26.0) an Unreal game with the kit is pressed for real.

**The games adapt to NetWatchr, not the other way around** (Matt, 2027-01-01: "I want stable and extensible tooling. I am not
just moving my tech debt around"). One right way per job: no option, fallback or special case that only saves a game some work.
Changing a command is fine when it is safer or needed for every engine. Each break goes in the release notes and in a prompt
for the agent of every game it touches, with what to change. A game's CI keeps working meanwhile, since it pins a version; a game started by
hand uses the installed NetWatchr, so its session hears about a break before that release is installed.

**The game kit.** Everything NetWatchr needs inside a game is the same job in every game, so it is written once per engine, here,
and not once per game. Found 2027-01-01: the eight Unity projects each hold a copy of the same five telemetry files, the two Unreal
games each wrote their own, and there are three different kinds of "hands" that click.

- The kit holds the telemetry, a mouse, keyboard and gamepad that exist only inside the game, finding a control by its words (shown, not
  covered, enabled, on screen, or the click fails), pictures, holding the game still, and quitting.
- The game supplies only its content: its own F1 commands and events, and one standard argument for the folder where it saves.
  With that, `drive` no longer needs `--saves`.
- At the start the kit says its version and what it can do. NetWatchr refuses what a game's kit lacks, in one plain sentence.
- NetWatchr installs it: `netwatchr-cli kit install <game>` writes the files and `kit check` fails in CI when they were changed or are
  too old. One way for all engines, since only Unity has packages that could do it.
- One name per thing. A picture is the kit's step `shot`, not an F1 command any more, and `app.quit` is the kit's.
- The same hands press in a game's own play tests, inside the engine's test runner. No game keeps hands of its own for tests.
- **`drive` needs the kit** (Matt, 2027-01-02: clicks through F1 commands, `--saves` and a second name for a picture never ship). Since 0.24.0 a
  Unity game with the kit can be driven, and since B2 (0.26.0) an Unreal one. Any other game is refused in one sentence.
- The kit compiles only into development builds, as telemetry does now: a release opens no port and takes no orders. Settled
  2027-01-02: Windows can't press keys in an untouched release build on a hidden desktop, since Unity reads its devices directly and those only reach
  the desktop that is shown. So `drive --release` plays a copy of the release with the kit put beside the game's own, unchanged files.

**Work on NetWatchr changes nothing in a game's repo or a template** (Matt, 2027-01-01): it may read their code, but edits, stages and
installs nothing there. Matt gets a prompt for each game's own agent instead: how to get this build of the kit and install it, what
to delete, what to prove, and where to report problems. What that agent finds wrong is fixed in the kit here, never worked around in
the game. This has to work before a release, from a build made on this computer; `kit check` in a game's CI waits for the release.

The pieces, one at a time, each shown to Matt before the next:

- [x] **A. One player, Unreal**, through the game's F1 commands. Built 2027-01-01. Its steps, sheet and clean ending stay; its clicks don't.
- [ ] **B1. The kit for Unity**, with real input (`Kits/Unity/README.md`). The first version was built and proven on 2027-01-02 on a small
  Unity project here (`Tests/UnityKit`), with both kinds of interface: UI Toolkit (three games) and uGUI (four games and the template). It
  is small, so that a real game tries it early. Still to do: Unity 1, by its own agent, then the Unity template, whose `Hands.cs` the kit's
  hands replace, in its play tests too; and what the README lists as missing, when a game needs it.
- [ ] **B2. The kit for Unreal**, the same way (`Kits/Unreal/README.md`, which lists what differs from Unity). The first version was built and proven on
  2027-01-02 on the small Unreal game here (`Tests/UnrealKit`; 0.26.0). It presses inside the engine, off screen, with the pointer really moving there. Unreal 1's agent
  has tried it, and its faults are fixed, and what it missed is built. Still to do: Unreal 2, which is only played on a server (C, built now).
- [ ] **B3. The kit for Godot.** First after 0.26.0 (the Standards session, for Matt, 2027-01-02). There is a Godot game now, called Godot 1 here: Godot 4.8 with C#, one player, no
  network code. It has hands of its own with the same step words, a log with a hook for the kit, and a launcher for a hidden desktop. Its session is asked to write down in its `docs/NETWATCHR.md` what Godot
  does differently. Building, testing and starting Godot games belong to this piece, and the Godot template comes from it. That game changes only through its own agent. It is proven on a small project in this repo's
  tests, and again on the first real game.
- **Long proofs** (the Standards session, for Matt, 2027-01-02): no build of more than about 10 minutes runs on Matt's PC. A long Unreal proof, such as the first server of a kind, which compiles the
  engine too, runs in the CI of the Unreal template, which is private. This repo is public, so it gets no runners of our own.
- [ ] **S. The scripts every game has a copy of**, in this order (Matt, 2027-01-01): the checks (US English, architecture, build limits), then
  tests, then building, then handing over a build and the version bump, then release check, release setup and publishing. See the next
  section. This is step 2 of the plan, for games. The three checks were built on 2027-01-02 (0.25.0): `spelling`, `architecture`
  and `build-limits`. Then `test`, the same day (0.25.0).
- [ ] **B4. Every other game moves over**, each by its own agent with a prompt from here: once, for the kit and the shared scripts
  together: install the kit, delete its own telemetry, hands, and the scripts that B and S replace, and show one drive from its title screen into play. Done when all nine games have.
  Scripts that need C to F go when those pieces are there.
  The kit and the new architecture check have to come in one change: seven Unity projects' own script refuses any assembly in `Packages/`, so it
  fails as soon as the kit is installed (tried 2027-01-02).
- [x] **C. Players on a Linux server**, each with their own steps. Built for Unreal 2027-01-02 (0.26.0): `drive --players`, and `--from` for an earlier run's saves. Unity is left: no small networked Unity game to prove it on. The server runs in its container (`Launcher` does that already)
  with a world of its own, never the project's. Steps for the server too, and players who wait for each other.
- [ ] **D. Checks by playing:** say what has to be true (an event, with its values, so often, before a time), and stop, crash or
  restart a process between steps. Exit code 0 only if everything held.
- [x] **E. A game that stays up between lists of steps**, for whoever decides the next step from the last picture. Built 2027-01-02 (0.26.0): `drive --stay`, `--more`, `--quit`.
- [ ] **F. Measuring:** the same steps with different numbers, and a table of what the game measured.

Two more that need B, and Matt's word before they start:

- [ ] **A playthrough of the built game with device input only:** first start with no save, the opening screens, new game, move,
  the main action, save, quit, continue. CI can require it before a release.
- [ ] **A check that fails when a game's tests press by calling** (`onClick.Invoke`, `ExecuteEvents`, `SendEvent`,
  `OnClicked.Broadcast`). The Unity template's own test hands do that today (`ExecuteEvents`), and games copied them, so B1 comes first.

**What each script does that NetWatchr can't do yet** (read 2027-01-01; the letter is the piece that brings it):

| Game | Script | What is still missing |
| --- | --- | --- |
| Unreal 1 | `drive.ps1`, `drive.sh` | Nothing known: `drive`, and `--package`, played it with one player |
| Unreal 1 | `duo.ps1` and its helpers | Nothing known: `drive --players` and `--from`. Not tried there yet |
| Unreal 1 | `botplay.ps1` | Nothing known: `--player-arg`, waits and pictures. Not tried yet |
| Unreal 1 | `burst.py`, `duoburst.py` | Pictures at exact moments, milliseconds after a key, in slow motion (D) |
| Unreal 1 | `check-solo.ps1` | Crashing the hidden server on purpose, restarting on the same world, checking events, no process left behind (D) |
| Unreal 1 | `check-online.ps1` | Two bots on a Linux server that restarts under them, and its server on another computer in CI (D) |
| Unreal 1 | `benchmark.ps1` | The same measurement for several amounts, as a table (F) |
| Unreal 2 | `look.ps1` | Its steps as F1 commands, which the game has to add; a fixed time step (A, later) |
| Unreal 2 | `play.ps1` | A game and server that stay up, standing still between lists of steps (C, E); keys held, the wheel, pictures in a row (B) |
| Unreal 2 | `gate-check.ps1` | The game closed and started again on one server, the same character each time; the packaged game (C, D) |
| Unreal 2 | `world-check.ps1` | Two sessions on one world that isn't the project's own, and comparing where characters were (C, D) |
| Unreal 2 | `party-check.ps1`, `party-steps.txt` | Two bots and steps for the server, and its server on another computer in CI (C, D) |
| Unity 1 | `offscreen.sh` | Starting a Unity game without a window (B), and keeping it up (E) |
| Unity 1 | `drive.py` | Names instead of numbers for places and scenes: the game can send them as its arguments' options (B) |
| Unity 1 | `click.py` | Real input on a hidden desktop, clicking a button by its words, waiting for a screen, the gamepad, release builds (B) |
| Unity 2 | `puppet.ps1` | A game that stays up and takes orders (B, E) |
| Unity 3 | `play-together.ps1` | A host and guests without a server (C) |
| Unity 3 | `fights.ps1`, `fight-report.ps1` | Many bot games compared with last time, and a report from the logs the game wrote (F). Only the report's description was read |
| Unity 4 | `measure-*.ps1`, `lib/Measurement.ps1` | A release server or player run with one amount after another, and its `measure.*` lines as a table (F). Only their descriptions were read |

## Scripts every game has a copy of

Matt, 2027-01-01: no one-off scripts for what all games should be doing. So steps 2 and 3 change for games: NetWatchr does this
work itself, in C#, and what differs goes in the game's `netwatchr.json`. A game keeps a script only for something no other game
needs. Apps and websites stay as step 3 says. Commands and exit codes change only for a reason, and every game it breaks is told (above). Secrets, such
as the key for publishing, stay in CI's settings: never in NetWatchr or its output.

Where copies differ, NetWatchr takes the best version of each fix for everyone and no game gets a setting to keep its old way. Only what is
truly the game's own (its name, modules, targets, limits) is a setting.

The copies in the nine games and the Unity template were compared on 2027-01-01. "Versions" counts different files, and a
version that differs only by the game's name needs no setting but that name.

| Script | What it does | Copies / versions | Where they really differ | Step |
| --- | --- | --- | --- | --- |
| `test.ps1` | The checks, then the engine's tests | 10 / 7 | Unity: one can use the graphics card, and accepts a run Unity calls "Skipped" when tests passed and none failed; one runs plain .NET tests first and draws in play mode outside CI; the template checks its NetWatchr arguments too. Unreal: names only. Now `test`, with one setting, `dotnetTests` | built |
| `check-us-english.ps1` | US spelling | 10 / 2 | Only drift: the Unreal copies lack the list of names that can't be respelled. No copy read C++, Python or settings files. Now `spelling`, which carries the words itself | built |
| `check-architecture.ps1` | Which assembly may use which | 9 / 4 | Three sets of rules for Unity: modules, layers, and the template's, which also keeps what needs a display off the server. Unreal has its own. Now `architecture`, with one set of roles for all: a game's `architecture/modules.json` already says which it uses, so no setting was needed | built |
| `build.ps1` | Builds with Unity | 8 / 8 | Most: names only. Others: a release server for measuring; a check that a release has no test hands in it; the template's Windows server, and putting back project settings that a server build changes. Two games have a build of their own. Now `build`, with one setting, `developmentOnly` | built |
| `lib/UnityEditor.ps1` | Finds and runs the editor | 8 / 5 | Fixes that the oldest version lacks: a retry when one of Unity's own tools crashes (three games), a time limit (two), a memory limit and Burst off (one). Now `UnityRunner`, with all of them, for `test` and `build`, and a `Library` for each build target in CI, which three games had | built |
| `build-server.ps1`, `package.ps1` | The Unreal server and client | 2 / 2 each | One has a time limit for the packing step, which once hung. The other compiles its client with the engine made from source, and puts the server beside a development client. Now `build`, with no setting: the target's own type says which engine compiles it | built |
| `check-build-limits.ps1`, `lib/Limits.ps1` | Compile limits, and the proof that they work | 2 / 2 each | Names only. Now `build-limits`; the limits are the ones `build` already has. `lib/Limits.ps1` stays in a game until its own build scripts go | built |
| `server/run.sh` | Starts the server in its container | 2 / 2 | Names only. `build` writes it beside the server | built |
| `lib/Unreal.ps1` | Finds and runs the engine | 2 / 2 | How often, and on what sign, a crashed editor is tried again; one starts test servers, the other stops games politely. `build` tries a crashed editor once more, and only on its crash messages | 2, half built |
| `netwatchr.ps1` | Fetches and calls this CLI | 7 / 6 | The pinned version, and a fix that four games lack: with declared parameters PowerShell takes `--arg` for its own. Replaced by one way to pin and fetch the version, the same in CI and by hand. A game keeps only the version number and whatever has to run before NetWatchr is there; how small that can be is settled in S | 2 |
| `hand-over-build.ps1` | Gives a tested build to the release job, by hash | 8 / 1 | Nowhere. Now `hand-over`, for the network check's builds too, which every `ci.yml` copied by itself | built |
| `release-check.ps1`, `bump-version.ps1` | Whether a version needs releasing; raising it | 8 / 2 each | Only comments. Now `release check` and `bump` | built |
| `publish-itch.ps1`, `setup-release.ps1` | Publishing, and its first setup | 8 / 8 each | Names, and the template's rule that both servers go with a networked game. Now `release publish` and `release setup` | built |
| `import-art.ps1` | Copies listed art into the game | 6 / 1 | Nowhere | 2, last |

## What it can't do here

- For every project and target, NetWatchr works out whether this computer can do it: the system, the engine, its modules and
  the tools.
- If not, the button is off and its tooltip says why and what can: "Unreal can't build for Windows on a Mac. Use the Windows
  PC or CI." The CLI gives the same sentence and a fixed exit code. `netwatchr targets <project>` lists everything with its
  reason.
- One table in `Core` decides this, with tests, so the app and the CLI can't disagree.

## Behaves the same everywhere

- Long options with two hyphens, `--` ends options, results on stdout and messages on stderr, `--json` for scripts, 0 for
  success, fixed numbers for failures.
- Ctrl+C and a stop signal end everything it started. Paths with spaces and both kinds of slash work. File names match
  upper and lower case exactly.
- CI tests the CLI on Windows, Linux and Mac.
