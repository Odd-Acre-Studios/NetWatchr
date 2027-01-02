# Handoff

Updated 2027-01-02 (UTC). `workplan.md` has the full record, `PLAN.md` the plan. This file is the short version for the next
session.

## Where the work stands

- Released: v0.23.0. What follows is on top of it and **not released**: the version wasn't raised, which is Matt's call.
- Done 2027-01-01:
  - Step 1 of the plan: one games folder and one apps folder on a Settings page, Refresh, a filter by state,
    right-click to hide or unhide, Godot games listed, folders that are gone dropped, playtests limited to 2 GB.
  - A settings file that can't be read is kept and the window says so.
  - CI: a running build isn't stopped by a newer push, one that hasn't started is replaced. The release check stops when
    GitHub can't answer.
  - `pack.sh` names the CLI's framework.
  - `drive` in the CLI, piece A of "Driving a game" in `PLAN.md`: one player, Unreal, through the game's F1 commands. Tried
    on the first Unreal game: nine pictures on one sheet, from the title to a fight and the menu. Matt saw it.
- Done 2027-01-02: the first Unity kit (B1; `Kits/Unity/README.md`), with `kit install`, `kit check` and `drive` for Unity. Proven on
  `Tests/UnityKit` in a built game and in play tests, in uGUI and UI Toolkit: clicks by words, keys, typing, gamepad, pictures, its
  own saves, silence, no window on the desktop, the game gone when NetWatchr is killed, a release without the kit. Matt has a prompt for
  Unity 1's agent, which tries it first. What that agent finds wrong is fixed in the kit here.
- Not proven:
  - `drive` on a packaged Unreal game, on a second Unreal game, and on anything but Windows.
  - The kit in a real game, in an IL2CPP development build, and pressing keys in an untouched release build on a hidden desktop.
  - That a game can be played: piece A's clicks in Unreal go through F1 commands, and its output says so. Real input there is B2.
  - CI: a push during a run waited for it to finish (seen 2027-01-01). A waiting run being replaced by a third push wasn't seen.
  - `pack.sh` was run up to `vpk pack`. The `vpk` tool isn't installed on the PC it ran on, so the last step wasn't.
  - The Settings page was tested in the headless window, with the folder dialog replaced. Windows' own dialog wasn't opened.

## Next

Only when Matt says so: what Unity 1's agent reports about the kit, then the Unity template, then B2 (the kit for Unreal), steps 2 to 4 of the plan, one at a time, and the rest of "Later" in `workplan.md`. Step 2 starts
with a question: `run` already means a server and clients of a game, and games' CI calls it.

## Decisions to keep in mind

- One logic, two presentations: everything lives in Core and Platform; the app and the CLI only show it.
- A game is a project with a `netwatchr.json`. Without one it is never listed.
- "Add folder..." is gone on purpose. A listed game outside the two folders (the Unity template) stays until its folder goes; it
  can be hidden.
- The limit of 2 GB for playtests was Claude's choice, the same as for recordings.
- Apps can't be listed or built before step 3, so the apps folder is only looked in for games.

- Games adapt to NetWatchr: one right way per job, no special case to save a game work, and every game a change breaks is told
  (Matt, 2027-01-01).
- No release has `drive` before B1 and B2 took out its F1 clicks and `--saves` (or it is left out of that release). Each game moves once, for
  the kit and the shared scripts together.
- Nothing is edited, staged or installed in a game's repo or a template from here. Matt gets a prompt for that game's agent (2027-01-01).
- Driving a game replaces the games' own scripts, in C#, and each game's session deletes its own afterward. Nothing in the games
  changes from here. Scripts every game has a copy of come into NetWatchr too (steps 2 and 3 of the plan).
- This repo is public: games that aren't already named in it are called by engine and number.
- For Unreal `drive` insists on `--saves`, because a game's hidden server may not be told `-UserDir` and would use the player's own world.

## Tried and failed

- Nothing is stuck. Older dead ends are in `workplan.md` under their releases, such as why a `DispatcherTimer` doesn't read
  the sessions (0.11.2).

## What it uses outside this folder

- `%APPDATA%\NetWatchr\App`: settings, logs, recordings and every game's playtests. Dev copies keep theirs in `Dev`, but
  share the playtests. `%LOCALAPPDATA%\NetWatchr` is the installed app; nothing else may go there.
- `%LOCALAPPDATA%\OddAcre\Telemetry\Sessions`: where running games register.
- The games folder and the apps folder named in the settings. Each game's own build scripts and `Logs`.
- Unity editors (the Hub's folder or `UNITY_ROOT`), Unreal engines (`UE_ROOT` or the registered ones), Docker with Linux
  containers for every server.
- Games call the CLI: their CI downloads it from this repo's releases at a pinned version, and a script in each game runs
  the one installed beside the app. Changing a command or option can break them.
- This repo's GitHub releases, for updates. gitleaks for the pre-commit hook. `vpk` to pack locally.
