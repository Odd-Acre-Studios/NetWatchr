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

1. **Folders.** (Done 2027-01-01, not released; `workplan.md` has the choices made.) One games folder and one apps folder in the settings; Refresh finds everything; no "Add folder...". Godot
   too. Drop folders that are gone. A limit for playtest recordings (3 GB on 2027-01-01).
2. **CLI for every target.** `netwatchr build <project> --target windows|mac|linux|linux-server`, plus `setup`, `test` and
   `run`. Released for Windows, Linux and Mac. (`run` already means a server and clients of a game, which CI uses: settle
   what it means for an app before changing it. The program is `netwatchr-cli`, since `NetWatchr.exe` is the app.)
3. **Apps and websites.** `netwatchr.json` says what kind of project it is, its commands, and which targets it has.
   NetWatchr calls the repo's own scripts, so it never needs to know how a project is built. (Today the file only
   describes games: `checks`, `tooling`, `window`, `singlePlayer`. No app has one yet.)
4. **The app on a Mac, then Linux.** Arranging windows side by side may stay Windows-only.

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
