# Handoff

Updated 2027-01-02 (UTC). `workplan.md` has the full record, `PLAN.md` the plan. This file is the short version for the next
session.

## Where the work stands

- v0.26.0 is the release of everything below; CI publishes it once its commit is pushed and passes. v0.25.0 was released on 2027-01-02. Its CLI was tried on Windows and Linux from the published files. `workplan.md` says what
  changes for games. The prompts for the template's and the games' agents are written; the template goes first, since six games take its parts.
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
- Done 2027-01-02 (0.25.0): the three checks of piece S (`spelling`, `architecture`, `build-limits`). `workplan.md` says what they do differently.
- Done 2027-01-02 (0.25.0): `test` (piece S), for Unity and Unreal, with a small Unreal game of this repo's own (`Tests/UnrealKit`). `workplan.md` has the choices and
  what each game must change.
- Done 2027-01-02 (0.25.0): `build` (piece S) makes every program of a game, Unity and Unreal. `workplan.md` has the choices and what each game must change.
- Done 2027-01-02 (0.25.0): `hand-over`, `bump` and `release` (piece S). `workplan.md` has the choices and what each game must change.
- Unity 1's agent has tried the kit. Its bug and four small points are fixed (0.25.0). Its three bigger requests (`workplan.md`)
  are built (0.26.0).
- Done 2027-01-02 (0.26.0): the first kit for Unreal (B2; `Kits/Unreal/README.md`), with `kit install`, `kit check`, `drive` and `drive --package`. Proven on `Tests/UnrealKit`, played with the
  engine and as the packaged program: every step, and clicks refused on a disabled, covered, hidden or doubled button. `workplan.md` has the choices, the guide what differs from Unity.
  Also fixed: two runs started in the same moment shared one folder.
- Done 2027-01-02 (0.26.0): what was left of Unreal 1's and Unreal 2's findings: `drive --players` (several players on a Linux server, Unreal), `--from` (an earlier run's saves), `--cores`, builds that say what
  they wait for, early events with their own time, and commands that other watchers hear of. Tried on `Tests/UnrealKit`, which has a server and a wave that everybody sees now. `workplan.md` has the choices.
- Done 2027-01-02 (0.26.0): telemetry is found in any release whatever it is called, and an Unreal game's package can carry the Windows server it starts for playing alone (`builtInServer`). Tried on `Tests/UnrealKit`
  ("Alone" on its title). `workplan.md` has the choices.
- Proven 2027-01-02 in Unreal 1's CI, with the published 0.25.0 (its run passed in full): `test`, `build` of the game and the Linux server, and `hand-over give` on one computer with `take` on another, a Linux one.
- Not proven:
  - An Unreal release (Shipping) that carries its own Windows server: it needs a build of more than an hour, and those don't run on Matt's PC. The Unreal template's CI shows it first.
  - From the work on 2027-01-02: the kit's note that typed letters changed nothing, seen in Unreal only; `--from` while the earlier run is still played; more than two players; and all of it in a real game.
  - The Unreal kit: with UMG or CommonUI widgets, and with two players in a real game. Unreal 1's agent played its game with it, one player, in both builds, and the five faults it found are gone there (its report; not checked here). Once, when a new package was started for the first time four times at once beside a compile, two of the four took
    more than the 10 seconds a game got to quit, and were closed by force. Not in 11 starts after it. A third took 9, so a game gets 30 now; why a first start is that slow isn't certain: most likely graphics pipelines still being made (the Unreal template's log, `workplan.md`).
  - Headless clients of `run` that were closed by force: three of five waited for Unreal's build tool, which is fixed, and one was still loading. One hung in the engine's own shutdown instead. It hasn't come back in 6 clients since.
  - `spelling` and `architecture` on Linux.
  - `test` in a Unity game's CI run, and on a real crash of Unity's own (only a pretend one).
  - `build` in a Unity game's CI run. Files of the games' last builds were read with the new checks.
  - `hand-over` for a release or a Unity game, and `release`, in a real CI run, an upload by the real butler, and a key stored by the real `gh`. The first release of a game proves them.
  - Installing 0.25.0, and updating to it from the app.
  - The Unreal release wasn't started by hand. The packaged development game is (`drive --package`), and both servers were, in their container.
  - `drive` on anything but Windows.
  - The kit in an IL2CPP development build, and `drive --release` on a real game.
  - Missing letters: in 2 of about 20 release runs of `Tests/UnityKit`, letters were missing from one UI Toolkit screen, both while a large Unreal compile ran. 0 of 10 on a quiet
    computer, 0 of 8 in a development build. The cause isn't known. If a real game shows it, compare with the same screen in the untouched release.
  - CI: a push during a run waited for it to finish (seen 2027-01-01). A waiting run being replaced by a third push wasn't seen.
  - `pack.sh` was run up to `vpk pack`. The `vpk` tool isn't installed on the PC it ran on, so the last step wasn't.
  - The Settings page was tested in the headless window, with the folder dialog replaced. Windows' own dialog wasn't opened.

## Next

Unreal 1's agent has tried the Unreal kit (its prompt is in `artifacts/prompts-unreal-kit`, ignored by git). Its faults are fixed. It gets a new build of the CLI, since 0.25.0 has no such kit, in a folder of
`artifacts` named for the commit, and tries those again: all five are gone. What it missed is built since. Both Unreal games can try `drive --players` once they have a newer CLI and its kit; Unreal 2 couldn't be driven before that.
After 0.26.0 the kit for Godot comes first (B3 in `PLAN.md`): there is a Godot game to prove it on now. Once 0.26.0 is out, the games' and the template's agents take it and try what is new: each game's next step is in `workplan.md`, "What changes for games". Left of piece S, and not in Matt's list: one way to pin and fetch the CLI (`netwatchr.ps1`), and `import-art.ps1`. The kit fixes and
piece S went out together in 0.25.0. Only when Matt says so: the Unity template, steps 2 to 4 of the plan, and the rest of "Later" in `workplan.md`. Step 2 starts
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
- `drive` needs the kit: no clicks through F1 commands, no `--saves`, one name for a picture (Matt, 2027-01-02). Each game moves once, for the
  kit and the shared scripts together.
- Nothing is edited, staged or installed in a game's repo or a template from here. Matt gets a prompt for that game's agent (2027-01-01).
- Driving a game replaces the games' own scripts, in C#, and each game's session deletes its own afterward. Nothing in the games
  changes from here. Scripts every game has a copy of come into NetWatchr too (steps 2 and 3 of the plan).
- This repo is public: games that aren't already named in it are called by engine and number.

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
