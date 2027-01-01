# Handoff

Updated 2027-01-01 (UTC). `workplan.md` has the full record, `PLAN.md` the plan. This file is the short version for the next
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
- Not proven:
  - CI: a push during a run waited for it to finish (seen 2027-01-01). A waiting run being replaced by a third push wasn't seen.
  - `pack.sh` was run up to `vpk pack`. The `vpk` tool isn't installed on the PC it ran on, so the last step wasn't.
  - The Settings page was tested in the headless window, with the folder dialog replaced. Windows' own dialog wasn't opened.

## Next

Only when Matt says so: steps 2 to 4 of the plan, one at a time, and the rest of "Later" in `workplan.md`. Step 2 starts
with a question: `run` already means a server and clients of a game, and games' CI calls it.

## Decisions to keep in mind

- One logic, two presentations: everything lives in Core and Platform; the app and the CLI only show it.
- A game is a project with a `netwatchr.json`. Without one it is never listed.
- "Add folder..." is gone on purpose. A listed game outside the two folders (the Unity template) stays until its folder goes; it
  can be hidden.
- The limit of 2 GB for playtests was Claude's choice, the same as for recordings.
- Apps can't be listed or built before step 3, so the apps folder is only looked in for games.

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
