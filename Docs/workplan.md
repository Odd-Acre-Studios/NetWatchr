# NetWatchr work plan

All dates in this file are UTC (YYYY-MM-DD).

## Open bugs

- [ ] **Unreal compiles with half the processor** (found 2027-01-02; the games' own scripts do the same). Unreal's build tool takes the limit of 16 GB for each
  process for the whole computer's memory, and runs 8 compilers where 16 fit. Nothing breaks, it is only slower. Find a way to tell it the truth without loosening the limit.

## Open work

`PLAN.md` has the plan, `HANDOFF.md` where the work stands.

From Unity 1's report on the kit (2027-01-02). Its bug and the four small points are fixed (decisions below).
The bigger ones are built (0.26.0). That game's old tools can go once its agent has tried them:

- [x] Hold a stick, trigger or key while other steps go on; turn with the mouse while something is watched; press an action by its
  name, whatever key it is on.
- [x] Play a release build, which has no kit.
- [x] A game that stays up between commands and takes pictures then (E); drawing without a window; an option's name instead of its number.

- [x] The Unity kit's own version is 0.3.0 with 0.26.0 (`package.json` and `GameKit.Version`), the Unreal kit's 0.2.0 (`OddAcreNetWatchr.uplugin`). Raise it with every release that changes the kit.

From the Unity template's move to 0.25.0 (2027-01-02; its session's report, not checked here). For the next release:

- [x] `drive` reports two errors at every start that are none: a stack trace names a method with "Exception" in its name. Another Unity game reported the same.
- [ ] A client that starts over alone is still reported as a client. The role is given once, at the start, in the Unreal kit too.
- [ ] The Unity kit's hands have no mouse wheel; the Unreal kit's neither. Looking around: `turn` came after 0.25.0. Compare it with what the template added to its `HandsInTests`,
  and see that a game's play tests can use it.
- [ ] The Linux CLI needs the ICU package: in a plain `ubuntu:24.04` container `netwatchr-cli version` of 0.25.0 stops with "Couldn't find a valid ICU package" (reported from an Unreal game's
  session, not checked here).

From Firefly Row's move to 0.25.0 (2027-01-02; its session's report, compared here with the kit's code and the game's staged `HandsInTests.cs`, nothing run). For the kit:

- [ ] Missing in both kits: the wheel (above). Dragging as one step: both can already do it with `hold mouse left`, `point` and `let go`, which came after 0.25.0 and no game has tried.
- [ ] Came after 0.25.0, so see whether the game can drop its own once it has them: looking around (`turn`), and keys that overlap (`hold key`). Its `During` also starts a second step partway
  through a first one, and looks at the game in every frame of it.
- [ ] Its other helpers, which every game's play tests could use: `While` (look at the game in every frame of a step), `Fails` (a step a player couldn't do has to fail, and say this), and a click on a
  control by its object's name, for an icon or a slot without words.
- [ ] The F1 window is drawn with IMGUI, whose words the kit can't see. Clicking a place in it hasn't been tried.
- [ ] `test` runs play tests with drawing on, where a game's old script may not have. The game then makes its banner itself, on the same object as the rest of its interface, so a test that took the first picture there
  measured another one. The report calls that one NetWatchr's, but the kit draws nothing: most likely it is the game's own. To say in the guide: a test asks for what it measures by name.

From Unreal 1's trial of the Unreal kit (2027-01-02; its session's report). One player with real clicks, keys and gamepad passed there in both builds, and its release has none of the kit.
Its five faults are fixed, and what it missed is built (0.26.0; decisions below):

- [x] An event takes no time of its own, so what a game logged before the kit started gets the time the kit heard of it.
- [x] Watchers hear nothing of a command another one ran: `commands.jsonl` has a `request` line, where that game's own telemetry sent a `command.run` event. Both kits are the same.
- [x] `drive` can't start on an earlier run's saves. `-saveFolder` through `--player-arg` is refused now instead of ignored.
- [x] A build that waits for another game's doesn't say so. One waited about 45 minutes.
- [x] Two players (C). That game can drop its own clicks, keys and picture for them once it has tried `drive --players`.
- [ ] Words that one widget paints, behind a screen the same widget paints: the click is made, and the answer says nothing changed. The kit can't know better unless the game tells it.
- [x] From Unreal 2's move to 0.25.0 (its session's report): `build` and `test` can't be told to use fewer cores, which it needs while other games are built on the same computer. Its old script gave
  Unreal's build tool `-MaxParallelActions`. Unity gets a limit on its processor time instead.

From Unreal 1, which tried the fixes of the five faults (2027-01-02; its session's report): all five are gone there, in both builds.

- [x] `type` said "ran" when its letters went nowhere. That game paints its whole interface in one widget, so the kit can't know whether a field is being written in. Both kits now answer as for a click: no
  words changed and no event was logged.

From another Unity game's move to 0.25.0 (2027-01-02; its session's report, not checked here):

- [x] A key that did nothing in one of seven drives was most likely the game's own (its later report): it ignores keys while it is landing, which took about as long as the script's fixed wait. Wait for words or an
  event there, not for a time.
- [ ] `click "<words>"` refuses a button under a tooltip, though the tooltip goes away as the mouse moves there (Unity kit). The Unreal kit moves the mouse first and judges then.
- [ ] Its play tests keep a small `HandsInTests` for looking around, dragging, the wheel, and clicking pictures by name. `turn` is there since; the other three are listed above.

From a third Unity game's move to 0.25.0 (2027-01-02; its session's report, not checked here):

- [x] `wait ui.opened screen=splash` failed in one of two runs: the game logged it before NetWatchr was connected, and such an event reached nobody. Both kits keep events for the first watcher now.
- [ ] `spelling` sees only whole words, so it misses `ColourPicker` and `_centre_`. That game's own test looks inside names and can go once `spelling` does.
- [ ] `architecture` has no role for a game with only rules and a screen: its rules have to be called `contracts`.
- [ ] `build` prints "Build succeeded" twice (seen here for Unreal too), and the count at the end of `test` ("60 passed") leaves out the .NET tests, 52 there.

From a fourth Unity game's move to 0.25.0 (2027-01-02; its session's report, compared here with the code, nothing run):

- [x] The kit couldn't hold a mouse button while the mouse moves, the only reason that game's puppet keeps its own hands. Built in 0.26.0: `hold mouse left`, then `point` or `turn`, then
  `let go` (in play tests `HoldMouse`, `Point`, `Turn`, `LetGo`). The game hasn't tried it.
- [ ] A run stopped for taking too much memory keeps only its log. That game's old script also kept how the memory grew and what the threads were doing.
- [ ] `see` needs the whole text of a line: `see "Tess Tanner"` fails on "Tess Tanner level 1 Mender". The error could name the closest match. The Unreal kit most likely needs the same.
- [ ] `drive` warns that the build is old when only a test file has changed.

From a fifth Unity game's move to 0.25.0 (2027-01-02; its session's report, compared here with the code, nothing run):

- [ ] The right-hand Ctrl, Shift and Alt have no name in either kit: `ctrl`, `shift` and `alt` are the left ones. That game's talk key is right Ctrl, so neither `drive` nor its play tests can press it by name.
- [ ] `release publish --dry-run` says it would upload to a target that isn't `user/game`. The real upload refuses it before anything is sent (`ReleaseRules.NotHere`); only the dry run leaves that check out. It should check a target that is set, and still run where none is.

From a sixth Unity game's move to 0.25.0 (2027-01-02; its session's report, compared here with the code, nothing run):

- [ ] `drive` asked for 1920x1080 and the pictures were 3440x1440. NetWatchr only passes the size at the start (`-screen-width`, `-screen-height`), so the game's own saved display settings probably win; not checked.
  Keep the asked size, or say that the pictures have another.
- [x] `build --only server` and `--only linux-client` of a game without the kit make good builds and then fail: "missing NetWatchr's telemetry", with the name of an assembly that game never had. The name is guessed from
  the game's other assemblies (`GameProject.TelemetryAssembly`). The message should say to run `kit install`. See too whether a release that still has a game's own telemetry gets through because of the same wrong guess.
  It did: 0.25.0 would have published one. Both are fixed (decisions below).

From a seventh Unity game's move to 0.25.0 (2027-01-02; its session's report, compared here with the code, nothing run):

- [ ] `see` passes while the words are still behind something black: that game fades in, `see` passed at 0.2 s and the picture at 0.8 s was still nearly black. Both kits look only for the words, and only `click` checks
  what hides them. `see` should wait until nothing plain covers them, and then `gone` has to agree with it. A fade made of a picture or a material stays unseen, as it is for `click`.

From the Unreal template (2027-01-02; its handoff, compared here with the decisions and the code, nothing run):

- [x] No release has the Unreal kit yet, so the template's CI can't run its button test. It uses the build of `e78ac2c` until 0.26.0.
- [x] `build` can't make an Unreal game's Windows server, and `UnrealPackager` refuses a package with one in it. That follows the rule of 2026-12-26 ("No server should ever be Windows"). Matt's standard of
  2027-01-01 replaced it: the one Server target is built for Linux, which is published, and for Windows, which the game starts for playing alone. Refuse one only where it doesn't belong, and correct what
  the docs here still say. The template's next piece, playing alone, needs it.
- Why a packaged game can take long to quit on its first start: most likely it waits for graphics pipelines still being made. The template's took 25 seconds beside a compile, with `Waited for PSO creation`
  in its log, and under a second on a quiet computer without that line. One run of each. A game gets 30 seconds to quit, so 25 was close.

Left out of `drive --players`, until Matt says so:

- [ ] Players on a server in Unity games. There is no small networked Unity game here to prove it on.
- [ ] Stopping, crashing or restarting a player or the server between steps (D), and pictures in slow motion, milliseconds after a key.

Next, after 0.26.0:

- [ ] The kit for Godot, with building, testing and starting Godot games (B3 in `PLAN.md`). Not started.

Later, only when Matt says so:

- [ ] Steps 2 to 4 of the plan, one at a time.
- [ ] Start builds by number (Matt).
- [ ] Build queue, second half: a build that only waits for a free runner isn't replaced by GitHub. A first step that fixes
  this is proven (2027-01-01) and in the shared app template. It comes with the app standard below.
- [ ] The shared app standard: everything in Matt's Avalonia standard that this app doesn't do yet. It waits for the shared
  app template.

## Milestones

| Milestone | What | Status |
|---|---|---|
| M0 | Repository: layout, privacy scanning, versioning, Velopack updates, release CI, docs | Done 2026-12-13 (0.1.0 installed, updated to 0.1.1 from the banner) |
| M1 | Game side (Odd Acre template): localhost telemetry API, session folder, launch arguments shared | Done 2026-12-13 (template `modules-v78`) |
| M2 | Live view: sessions, players, round trips, tick health, events, warnings, recording | Done 2026-12-13 (v0.2.1) |
| M3 | Launcher: build, start, tile, stop and restart servers and clients | Done 2026-12-13 (v0.3.1) |
| M4 | Live controls: command table, emulation, diagnostics; restarts where needed | Done 2026-12-13 (v0.4.2, template `modules-v81`) |
| M5 | CLI: `run` and `check`; the play scripts become wrappers or retire | Done 2026-12-13 (v0.6.0, template `modules-v83`: `check` and `play`; the play and check scripts retired) |

Each milestone ends with Matt using it.

After M5, NetWatchr grows with the games that use it (the release notes below name the projects of the time):

- **0.7.0 (2026-12-13):** the network check's ninth rule, own belongings (proto-netcore 2b): every snapshot a client
  took matches what the server sent its player (version and fingerprint), and it took the server's last one.
- **0.8.0 (2026-12-14):** Stop all on each session's heading: quits every running process of that session, the
  clients before the server (Matt: "quickly cleanly quit the whole session"). Core's `Launcher.StopEachAsync`.
- **0.9.0 (2026-12-14):** the network check's tenth rule, Bound items (proto-netcore 2c): a Bound item dropped on
  the ground is shown to no client but its owner's.
- **0.9.1 (2026-12-14):** fixes a crash on clicking a session's heading, a different cause from 0.4.2's: Windows
  reused a process id (an ended session's client2 and the next session's server were both 62116), and the page keyed
  its rows by the id alone, so its refresh failed (it stopped updating) and the click crashed it. Rows are keyed by
  session and id; the details look a process up in its own session.
- **0.10.0 (2026-12-14):** the dedicated server runs on Linux, in a container (Matt: "I don't want to mess with
  windows servers"): a networked game's development build is its Windows player and its Linux dedicated server
  (`BuildKind.LinuxServer`); Launch, `run` and `check` start the server with an attached `docker run` of `ubuntu:24.04`
  (Unity 6.7's server supports 22.04 and 24.04), the build mounted read-only, the session's folder and the
  registrations mounted, the game's UDP port and a fixed telemetry port published. The server registers under the
  container's name; `ContainerRegistry` reads it as the `docker run`, so liveness, the rows and stopping work as for
  any process (a server that won't quit is `docker kill`ed). Without Docker, or without the server's build, a launch
  is refused with the reason (Matt: refuse and say why).
- **0.11.0 (2026-12-15):** the CLI on Linux, for the Linux runner's network check (build-runner's `matt-pwr-wsl`):
  `netwatchr-cli-linux-x64.tar.gz` on each release (the CLI and Platform also build for plain .NET; nothing Windows-only
  runs headless). On Linux the clients are containers too (`LaunchPlan.ContainerClients`): the game's Linux client build
  (`Build/LinuxClient`) in `ubuntu:24.04`, headless, on the server container's network (so 127.0.0.1 is the server, as
  on Windows), each client's telemetry port published from the server container. Proved in the WSL runner, as a job
  would run it: OK, 1425 events, 23 actions confirmed.
- **0.11.1 (2026-12-15):** rule 9 (own belongings) excuses a last snapshot sent as its player left: the answer to the
  player's last request, sent the moment the server saw them go, can't be taken (the Linux runner's first CI-style run:
  client1 quit as its unequip's snapshot went out, both at 31.4 s on the server). An earlier snapshot, or one the player
  had a second to take, still fails. Re-checked on that session: OK; three fresh checks on the Linux runner: OK.
- **0.11.2 (2026-12-15):** sessions stopped being found (Matt: a new game's launch never showed in Sessions, and its
  server container was left running). The app's log had no "Sessions" line after 14:10; a dump of the running app
  showed the monitor's next scan due at 14:21:29 UTC and the UI thread's list of running timers empty: the
  `DispatcherTimer` that pumps the monitor had stopped firing, with no exception logged and nothing in Windows' system
  log. Why it stopped is still unknown. The pump now posts to the UI thread from a thread-pool timer (`UiPump`): it
  can't be dropped from the dispatcher's list, a pump that throws doesn't stop the next, and a gap over 5 s is logged
  ("the pump didn't run for N s") so a repeat shows. A crash's log line now holds the whole exception with its inner
  ones (a background task's "Access is denied" at 16:25 had no stack). The games list can be put in order by dragging
  (Matt), kept between runs.
- **0.12.0 (2026-12-15):** check rule 11, others see swings (proto-character 2d): every swing the server saw a player
  start (`swing.shown`), every other client saw (`swing.seen`, the same player and count), unless it came before that
  client knew the player (`swings.known`) or in the session's last second. Checked on a real proto-character session
  (two bots, 11 swings, each seen by the other client): OK.
- **0.12.1 (2026-12-16):** NetWatchr closed itself (Matt: "does NetWatchr keep crashing randomly?"). Its log, now with
  whole exceptions (0.11.2), said where: "Access is denied" from `Process.HasExited` in `SessionDirectory.IsAlive`, from
  the session scan. A stale registration (a game killed before it unregistered) held a process id Windows had given
  to a protected process. 0.11.1's timer had died of the same exception silently (that stall's cause, now known);
  0.11.2's pump let it reach the UI thread's crash handler, which closed the app. `IsAlive` now counts a process it may
  not inspect as not ours (a test registers Windows' process 4 and fails without the fix), and a failing pump is
  logged (at most once every 10 s) and never stops the next or the app. A timed-out telemetry connection's aborted
  attempt is now read, so it no longer shows as dozens of "Crash: background task" lines.
- **0.13.0 (2026-12-16):** one way to start a game (Matt: "Just choose if you want SP or MP and then choose your
  options based on your choice"): the Games page's single player or multiplayer choice, that choice's options, and one
  Start; the choice is kept. Build first is kept for each game, and with No a build older than its project (its last
  commit to Assets, Packages or ProjectSettings, or a file git sees changed since) is warned about once; Start again
  plays it anyway (Matt played a build from before the feature he was testing, with nothing to say so). `run --seconds`
  has no upper limit (the overnight soak's 3-hour run was refused at 3600; Matt: "I don't see a reason for the cap").
  The network check says how a client that never joined ended: still running or its exit code, whether it wrote its
  Unity log, and the first lines it printed (where `docker run` says why a container didn't start).
- **0.13.1 (2026-12-16):** an editor that builds and then never exits no longer holds Start: once its log says "Build
  succeeded" it gets 60 s, then it's stopped, the build stands, and the output and log say so (proto-numbers: the
  Linux server built in 19 s and Start waited 10 minutes until Matt canceled). Single player's Start shows the Sessions
  page once the game is up and frees the page (Matt: it stayed with Cancel lit); its lines still follow in Output until
  it closes, and Start waits for that one to close.

## Tests to convert

UI tests that still run a view model's command or set its properties for the step under test, instead of clicking
the real control (CLAUDE.md, "Test what's clicked by clicking it"; Matt, 2026-12-14: project-wide). Convert each when
it's next touched, and take it off this list.

- `GamesUiTests.cs` (7 places)
- `SessionsUiTests.cs` (10 places)

## Decisions (newest first)

- **0.26.0 (2027-01-02):** the Unreal kit, two players, Unity 1's three requests (the entries below), and two things more (Matt: build all of it). Claude's choices:
  - **An Unreal game can carry its own Windows server** for playing alone: `"builtInServer": true` in its `netwatchr.json`, and `build --only package` and `build --release` make it from the one Server
    target and put it in `Server/` of the game's folder, as in a Unity game. Matt's standard of 2027-01-01 replaced the rule that no server is ever made for Windows. What stays: a networked server is a
    Linux one, NetWatchr starts no other, and a Windows one in a game that doesn't say so is refused. One setting instead of a build of its own, so that a game never ships without its server, or with an old one.
  - **Telemetry is found whatever it is called** (`TelemetryTrace`): by the option that every telemetry reads, `telemetrySessions`, and by the kits' names, in the code of every program, Unity and Unreal,
    by `build`, `hand-over` and `release publish` alike. It was looked for under one guessed name, and not at all in an Unreal game's release folder. The words were in every development build looked at on this computer (five games and both test games)
    and in none of the releases.
  - A development build without telemetry says to run `kit install`. One with a telemetry of its own by another name is a good build now.
  - Proven on `Tests/UnrealKit`, a development package: its title's "Alone" starts the server, which listens for players on 127.0.0.1 only and has no window; a wave pressed by key is counted by it; it is gone
    when the game quits, and 2 seconds after the game is killed. Every telemetry check has a test, and the old CLI passed a pretend release that this one refuses.
  - **Not proven:** a release (Shipping) with its own server. That compiles the engine once more, far over the 10 minutes a build may take on Matt's PC. The Unreal template's CI shows it first.
  - Every development build of Unreal also opens a port for its own tracing, on all addresses (`Control listening on port` in its log). Not NetWatchr's, and the same in the game.
  **What changes for games:**
  - A game with the Unity kit 0.2.0 or the Unreal kit 0.1.0: `kit install`, commit the kit, and pin 0.26.0 in the same change. `kit check` fails on the older kit.
  - A release that names `telemetrySessions` or a kit anywhere in its code fails. Keep what a game passes on to its own server inside the same `#if` as its telemetry.
  - The Unreal template: `builtInServer`, then its game starts that server (`Kits/Unreal/README.md`).

- **2027-01-02 (0.26.0):** what was left of Unreal 1's and Unreal 2's findings (Matt: build it all). Claude's choices:
  - **Two players** (`drive --players N`, 1 to 8): the game's Linux server in its container, then the players one after another, so they always join in the same order. Steps begin with `player1`,
    `player2`, `all` or `server`, and go in order: one player waits for the other with `see` or `wait`. With several players a step that doesn't say who is refused before anything starts.
  - **Every run has its own world.** The server saves in the run's folder, never in the project's `Saved`, and must say so in its hello, or no player joins.
  - **The server goes with NetWatchr.** Its container quits when NetWatchr is killed, since nobody would find it.
  - **A game that is only played on a server** gets one player on one without asking. That was refused before.
  - **An earlier run's saves** (`--from last` or a folder) are copied, for Unreal with its settings. The earlier run is never changed. A run of one player can't go on as one with a server, or the other way
    round: the world is in another place.
  - **Early events** go out with their own time through `EventAt`, in both kits. The game says when, since only it knows.
  - **Events from before anybody watches** (up to 500) are kept in the game and go to the first watcher, right after the hello. A `wait` in the first step can't miss them by chance any more.
  - **A command another watcher ran** reaches everybody else as `command.asked`, with what was asked and whether it ran. It is not `command.run`, which a game may send itself for its own reasons.
  - **A build that waits** says whose build it waits for and since when, again every 5 minutes, and how long it took. Waiting no longer uses up the 30 minutes a compile may take.
  - **`--cores N`** for `build` and `test`. Unreal's build tool runs so many compilers. Unity, and what else a build starts, get no more processor time than so many cores have: nothing is pinned to a core.
  - `NetWatchr` calls a line of a stack trace no error any more, unless it is Unity's own `Debug:LogError`.
  **What changes for games:** nothing breaks. Both kits have to be installed again for the events and commands.

- **2027-01-02 (0.26.0):** what Unreal 1's trial of the kit found wrong. Each was seen on `Tests/UnrealKit` or has a test that fails on the old code. Claude's choices:
  - **A game no longer waits for somebody's build.** Run with the engine, every Unreal game asked Unreal's build tool which platforms it has, and that waits for any build in progress: two clients
    were killed while they waited. NetWatchr starts them with `-Multiprocess`, which leaves that out, and `-MultiprocessSaveConfig`, so that they still save their settings. Six clients of six quit by
    themselves beside a compile, in runs of 14 seconds; one of four did before, in 12.
  - **A game gets 30 seconds to quit,** no longer 10. A packaged one took 9 the first time it ran, and two like it were closed by force.
  - **`click` goes to words that take no mouse yet** and judges once it is there: an interface may take the mouse only while it is over something.
  - **The last step may quit the game,** such as a click on its own "Quit". It counts only as the last one, and only when the game ends without an error.
  - **What a build writes into a plugin** (`Binaries`, `Intermediate`) no longer makes a server be built again, or a build look old.
  - **A server on its own in a container** doesn't try to register where nobody looks, which cost it 2 seconds and an error.
- **2027-01-02 (0.26.0):** the first kit for Unreal (B2; Matt: the same steps, names and commands as the Unity kit, and real input). Its guide, and all that differs from Unity, is
  `Kits/Unreal/README.md`. The kit's version is 0.1.0. Proven on `Tests/UnrealKit`. Claude's choices:
  - The game is drawn off the screen (`-RenderOffScreen`), not on a hidden desktop as Unity is: Unreal then has no window at all and a pointer of its own, so Matt's can't be touched by mistake.
    Steps are refused in any game that was started otherwise.
  - The kit reads words from what Slate paints, not from its widgets, so an interface that one widget paints by itself works too. What can't be told apart there is in the guide.
  - It is a plugin in the game's `Plugins` folder. The game names it in its `.uproject` and `Build.cs`, both only for development. In a release it refuses to compile, and `build` looks for it in
    every program it makes.
  - `drive` plays what `build` makes for sessions, the project with the engine. `--package` plays the packaged development game. `--release` is refused for Unreal.
  - Left out until a game needs it: dragging, the wheel, and hands in a game's own engine tests.
  **What changes for games:** nothing breaks. An Unreal game with the kit can be driven. Unreal 2 could not at first: it is only played on a server (C, built the same day).

- **2027-01-02 (0.26.0):** two driven runs of one game that started in the same moment got the same folder, and played each other's game. `RunFolders` gives each its own now, for Unity
  too. Found by starting four at once.

- **2027-01-02 (0.26.0):** Unity 1's three bigger requests (Matt: all three, in the release after 0.25.0). Proven on `Tests/UnityKit`, in a built game, a release and play tests. Claude's choices:
  - `hold` and `let go` are steps of their own, beside the steps with a time. `press` finds an action by its name among those the game listens to, and presses what it is bound to now.
  - A release is played as a copy with the kit beside it. An untouched one hears neither mouse nor keys on a hidden desktop, and photographing it from outside would be a second way for everything.
  - A game stays up for as long as the command that started it runs. A hidden program of its own would have been left behind sooner or later.
  - Nothing new for "drawing without a window": `drive` draws in a real window on a desktop nobody sees, as a player's computer does. A game's own way to draw into textures can go.
  - An option's name works wherever a command takes a number (`drive`, `command`). When two differ only in capitals, the exact one is meant. A name nothing has is answered with those like it.
  **What changes for games:**
  - Nothing breaks. A game with the kit: `kit install` again. `drive` says so by itself when a step needs the newer kit.
  - Unity 1, for its own agent: `click.py` and the game's `-steps` become `drive --release`. `offscreen.sh` becomes `drive --stay`, `--more` and `--quit`, and `drive.py` the steps themselves: `wait` and
    `shot` are the same, `press confirm` is the kit's own, and `go weald` is `go place=weald`. For that its F1 table gives those arguments `Options` with the names of places, scenes, beats and
    fights, in the order of their numbers. Then `Offscreen.cs`, its F1 `press` and its screenshot by F1 go. Its layouts folder is `--player-arg=-layouts --player-arg=<folder>`.
  - Unity 1, not replaced: `-everyframe`, which measures how fast it draws. Its docs and its store pictures name the old tools.

- **0.25.0 (2027-01-02):** the scripts every game has a copy of are commands now (piece S of `PLAN.md`): `spelling`, `architecture`, `build-limits`, `test`, `build`,
  `hand-over`, `bump` and `release`, with the kit 0.2.0 and the entries below. Unity 1's three bigger requests go in the release after it (Matt).
  **What changes for games:**
  - Every game: nothing breaks. What a game's CI calls today takes the same arguments and answers the same. Each game moves to the new commands once, by its own agent;
    the entries below say what it changes for each.
  - Except `check`, which looks at the right process now: a server in a container that leaves its session file behind is found, and fails.
  - A game with the kit 0.1.0: `kit install`, commit the kit, and pin 0.25.0 in the same change. `kit check` of 0.25.0 fails on the older kit. Steps that clicked a heading
    beside a disabled button fail now, as they should.
  - Nothing of `release` was run against the real itch.io or GitHub yet. The first release of a game proves it: start with `release check`, then `release publish --dry-run`.

- **2027-01-02 (0.25.0):** an Unreal game's released server can start. Unreal puts how a program was compiled in its name (`<name>Server-Linux-Shipping`), and the `run.sh`
  beside the server named the development one. `build` didn't notice, since it only looked for a file that begins with the right name; now it looks for the exact one, for the Windows
  game too. Found by starting the first one: it listens on its port in its container now.

- **2027-01-02 (0.25.0):** handing over a build, raising a version and releasing, the last parts of piece S that Matt listed. `hand-over give|take` replaces
  `hand-over-build.ps1` and what each game's `ci.yml` copied by itself, `bump` replaces `bump-version.ps1`, and `release check|publish|setup` the other three. The copies differed in
  comments only, but for one rule of the Unity template. Nothing was uploaded, tagged or stored to prove them. Proven with builds of `Tests/UnityKit` and `Tests/UnrealKit`, `take` also on Linux
  with the shared folder read-only; a pretend butler and `gh`; a git repository on this computer as the remote. What `release check` decides is what the old script decides for all seven Unity
  games and the template, for a push to main, a pull request and a repository without a page. Claude's choices:
  - The build for the network check is handed over like the release, with a hash. Debug folders stay behind in both.
  - **The network check's handover brings `netwatchr.json`.** No game's `ci.yml` copied it, so Firefly Row's six gameplay rules were never checked in its CI.
  - A release is looked at again before it is handed over: a game's development build is in the same folder.
  - `take` only writes to a folder that is new or empty. The release's script emptied the one it was given.
  - `give` removes this repository's handovers of more than a day ago.
  - `bump` and `release check` refuse a version that is lower than the last release. Until now `release check` would have released it.
  - `release publish` looks again, uploads and tags, in one step, and only in CI on `main`. By hand the old script uploaded without a tag, and CI then released the same version again.
    `--dry-run` shows from any computer what would go.
  - A build with NetWatchr's telemetry anywhere in it isn't published. A game that declares a server part must have both of its servers in it, as the template's had to.
  - itch.io's butler is fetched anew for each release, as before.
  - What games must change (each game's agent, when it moves over):
    - Every Unity game, in `ci.yml`: both steps that hand over become `hand-over give`, and "Remove old handovers" goes. Each step has a `build-hash` in its outputs, which the other job
      passes to `hand-over take --hash`. `release check` reads `ITCH_TARGET` from the environment and has no `-ItchTarget`. The release job is `hand-over take`, then `release publish` with
      `BUTLER_API_KEY`: "Is the version still unreleased?" and "Tag the release" go. The Linux job no longer finds `netwatchr-version.txt`: the workflow names the version once, for both.
    - Firefly Row: until it moves, its `ci.yml` has to copy `netwatchr.json` too. Its six rules may then find something.
    - Both Unreal games: the server arrives in `Build/LinuxServer` of the folder it is taken to, not in `<run id>/server`. Their jobs' requests to each other stay in `<run id>`.
- **2027-01-02 (0.25.0):** the network check no longer fails on another game's old registration (reported by the Unity template's agent). A killed game leaves
  its file in `Sessions`, and Windows gives its number out again. Seen once: a file two days old, of another game, had the number of a container's own command. NetWatchr only asked
  whether a file with that number was there. It now asks for the registration it saw itself, by its start time, and for a container by the container's name. So a server in a container that
  really leaves its file behind is found now too, which it wasn't. The app's "lost" flag had the same fault. Files of killed games are still not deleted: they are the games'.

- **2027-01-02 (0.25.0):** `build` makes every program a game has, the third part of piece S. It replaces `build.ps1`, the rest of `lib/UnityEditor.ps1`,
  `build-server.ps1`, `package.ps1` and `server/run.sh`. `build <folder>` and `--release` mean what they did, and the exit code is 0 or 1 as before. New: `--only
  game|server|linux-client|package`, `--il2cpp`, and for Unreal `--release`. Proven on
  `Tests/UnityKit` (every kind, a release that holds a `developmentOnly` name, and a Library for each target with CI's variable set) and on `Tests/UnrealKit` (the Linux
  server, which starts in its container; the Shipping game, by the installed engine; the development game, by the one made from source). Claude's choices:
  - One new setting, `"developmentOnly": ["DebugPanel"]`: names of the game's own code that no release may hold. A name that is missing from the development game
    fails too, or a renamed one would go unnoticed.
  - A build is good only when its log says so and the program is there, under the product's name. Until now Unity's exit code was enough.
  - A game that declares a server part and a client part has both looked for in every build, the server beside the Windows game included.
  - Unity's `ProjectSettings.asset` is put back after every build, and NetWatchr says so. The bug the template's agent reported is closed: on `Tests/UnityKit` an IL2CPP build
    changed the file while it ran, and git found nothing afterward.
  - On a build server each of Unity's targets keeps its Library, for every game, and a run is stopped after 30 minutes. By hand there is no limit.
  - Unreal's server and packaged game are made here, not by the game's script. Its `TargetType` says which engine compiles the client, so no game needs a setting.
    A step that hangs is stopped, and a crashed editor or compiler is tried once more.
  - Nothing is zipped: that belongs to handing over a build.
  - `run --build release` of an Unreal game is refused, as it was: a session runs the development build.
  - What games must change (each game's agent, when it moves over):
    - Every Unity game: nothing for `build` and `--release`. `--only linux-client` and `--il2cpp` need the build script's `PerformLinuxClientBuild` and `PerformIl2CppBuild`.
    - Unity 1: its own zip and its other output folder are gone. It has no IL2CPP or Linux methods, and needs none until it wants those builds.
    - Unity 2: add its test hands to `developmentOnly`.
    - Unity 3: what ships is named for the product, with its space, as the other games' is. Its builds for playtesters on a Mac and on Linux stay its own.
    - Unity 4: `PerformLinuxServerReleaseBuild` becomes `PerformReleaseLinuxServerBuild`, and its measuring looks in `Build/Win64/LinuxServer`. The release is made first.
    - The Unity template: add `NetStatusLabel` to `developmentOnly`. Its next games have it from there.
    - Both Unreal games: nothing. Unreal 2 no longer gets a server beside its development client: `--only server` makes it, in `Build/LinuxServer`.

- **2027-01-02 (0.25.0):** `test`, the second part of piece S: a game's checks, its plain .NET tests, then its engine's tests. It replaces `test.ps1` and the
  part of `lib/UnityEditor.ps1` that runs Unity, and shares `UnityRunner` with `build`. Proven on `Tests/UnityKit` and the new `Tests/UnrealKit`, each also with a failing
  test, a filter that matches nothing, and code that doesn't compile (Unity) or a crash (Unreal). The last results of all nine games and the template read the same as with
  their scripts. Claude's choices:
  - One new setting, `"dotnetTests": ["tools/rules-tests"]`, for the one game whose rules have plain .NET tests.
  - Play Mode draws, without a window, for every game. On a build server nothing draws, and a run is stopped after 30 minutes.
  - A run in which nothing passed fails. The Unity scripts called it good.
  - A run that Unity calls "Skipped" is good when something passed and nothing failed. A fixture whose setup fails is a failure.
  - When Unity or one of its tools crashes, it runs again, at most three times in all. Compile errors, failing tests and a reached memory limit never do, nor does
    a crashed Unreal editor: that is as likely the game's.
  - The Unreal game is always built first. An unchanged one takes seconds, so there is no `-SkipBuild`.
  - A project that another Unity has open is refused before Unity starts. In batch mode Unity only exits with 1 and doesn't say why.
  - `ProjectSettings.asset` and the render pipeline's global settings are put back after every run, `build` included. Until now only after a crash; the test that
    expected the change to stay was changed on purpose.
  - A crash's log is kept in `Logs/unity-crashes/` (it was `burst-crashes`), in CI also in `RUNNER_TEMP/unity-crashes`.
  **What changes for games:** nothing until they move over (B4), except that `build` no longer leaves those settings files changed. Then: Unity 1 has to
  declare its parts in `architecture/modules.json` and its .NET tests in `netwatchr.json`; Unreal 2's `CONTENT.md` names `-SkipBuild`; the Unity
  game with a `-Graphics` switch drops it, and its picture tests run by name with `--only play --filter`.
- **2027-01-02 (0.25.0):** the Unity kit after Unity 1's report. Each fault was first seen on `Tests/UnityKit` with the old kit. Claude's choices:
  - When a heading says the same as a control, the control is meant, even when it can't be clicked. The old kit also clicked the heading beside
    a disabled button and said that it worked. Something that fills the screen takes the mouse for itself, not for the words on it.
  - A click waits for a plain color over the words to go, and fails when it doesn't.
  - A click on words that changes no words and logs no event is answered with that after a second. It isn't a failure, since it can be right.
  - `drive` puts back what Unity remembers about the game's window (`WindowMemory`). `PlayerPrefs` stay shared.
  - `pad lt` and `pad rt`.
  - The tests of `DriveSession` now run on one thread, as the CLI does. They let it go on on a second one, and failed by chance (8 of 180 runs
    on a busy computer, then 0 of 180).
  **What changes for games:** a click may now fail where it used to hit a heading, a screen's background or words under a black fade.
- **2027-01-02 (0.25.0):** the three checks of piece S, as `spelling`, `architecture` and `build-limits` (Matt: the checks first, then a table of where old
  and new disagree). Each was compared with the old script on all nine games and the Unity template, the architecture check also with every part made
  to use every other. Claude's choices:
  - No new setting in `netwatchr.json`. What differs is already in each game's `architecture/modules.json`: one table of roles covers modules,
    layers, the template's server and client, and Unreal.
  - `spelling` also reads C++, Python, `.ini` and other text that the scripts skipped. It finds 34 words in three games (Unreal 1: 26, Unreal 2: 4, one Unity game: 4).
  - `architecture` is stricter than some copies: a role nobody knows fails in Unreal too, a composition root's editor or tests can't use other tests, and
    a reference by an id that nothing explains fails. It is looser in two: what is in `Packages/` or `ThirdParty/` is free, and Unity 3's tests may
    use tooling, as everywhere else.
  - This repo's CI still runs its `check-us-english.ps1`, since the apps share that file. A test runs the new check on this repo as well.
  **What changes for games:** nothing until they move over (B4).
- **0.24.0 (2027-01-02):** the first release that can play a game: the Unity kit, `kit install`, `kit check` and `drive`, and the
  entries below that had no release yet. Taken out before it shipped (Matt): clicks and keys through an Unreal game's F1 commands,
  `--saves`, and a picture as an F1 command. `drive` refuses an Unreal game in one sentence until it has a kit (B2).
  **What changes for games:**
  - Every game: nothing breaks. `build`, `run`, `play`, `check`, `command`, `sessions` and `games` take the same arguments as in 0.23.0, and a
    game without the kit works as before. Playtests are now deleted from the oldest once all games together pass 2 GB, never one from the last
    day or with a `pinned` file: pin what has to stay.
  - A Unity game that takes the kit, by its own agent (`Kits/Unity/README.md`): it deletes its own telemetry, saves where `-saveFolder`
    says, and leaves `app.quit` and pictures to the kit. Its CI has to pin 0.24.0 or newer in the same change, since an older NetWatchr
    looks for the game's own telemetry in the build and fails.
  - Unreal games: nothing to do, and no `drive` yet. Keep the scripts that drive them.
  - The listed games come from one games folder (Settings page), no longer from "Add folder...".
- **2027-01-02 (0.24.0):** the first Unity kit, piece B1 of "Driving a game" (Matt: only in NetWatchr's repo, proven on a small Unity
  project here, then a prompt for the first game's agent). Claude's choices: the kit is a package inside the game's `Packages` folder, copied
  by `kit install` from the CLI, which carries the files; a game's copy is exactly the same or wrong. A driven game gets a real window on a
  hidden Windows desktop instead of `-batchmode`, so that it gets its mouse and keyboard from Windows as a player's does. The kit presses by
  events on those devices, and sends typed letters to the game's own window, since Unity's text fields read nothing else. The
  game says where it really saves, and isn't played if that isn't the run's folder; so `drive` needs no `--saves`. Only
  a run that `drive` started can be played by steps: a person's game refuses. Words that are covered, disabled or on two buttons fail.
- **2027-01-02:** to look at later: `command <label>` takes the newest process with that label from any game, so two sessions that both
  drive a "local" game can quit each other's. Process ids are safe.
- **2027-01-01:** games adapt to NetWatchr (Matt: "stable and extensible tooling", "no slop just to make a game not have to rework
  anything"). Commands may change for safety or so that every engine works, and each game that breaks is told. Proposed from that, and not
  built: one kit per engine, installed by NetWatchr, instead of each game's own telemetry and hands (`PLAN.md`, "The game kit").
- **2027-01-01 (its clicks, keys, pictures and `--saves` never released):** `drive` in the CLI, piece A of "Driving a game" in `PLAN.md` (Matt: check in after one player
  in Unreal). It starts a game off screen and silent, does a list of steps and puts the pictures on one sheet. Claude's
  choices: every step is checked against the game's table before the first one; it stops at the first failure; exit 0 only
  if every step worked. `--saves` is required, `none` included, so nobody's own world is used without a decision. The game
  is tied to NetWatchr by a Windows job, since a game nobody sees would otherwise run on if NetWatchr were killed. The newest 20
  driven runs of a game are kept. SkiaSharp draws the sheet: Avalonia already ships that version. Clicks go through the game's
  F1 commands, so the output says that it doesn't prove the game can be played; real input is piece B.
- **2027-01-01 (0.24.0):** step 1 of `PLAN.md`, folders. The settings name one games folder and one apps folder, on a
  new Settings page; Refresh (was Reload) finds every game in them, and "Add folder..." is gone (Matt). Settings from before
  are moved over by themselves: the games folder is where most listed games sit, the apps folder is `apps` beside it. A
  listed game elsewhere (the template) stays until its folder goes. Choosing another folder drops the old
  one's games. Folders that are gone are dropped, unless their whole drive is missing; a game that moved keeps its place
  and its Build first choice. A game is hidden, and shown again, by right-clicking it (Matt: "right click to
  hide/unhide"; it was a Remove button), and the list filters by state: not hidden, networked, not networked, can't be
  started, hidden, all. A hidden game keeps its place; the filter isn't remembered. Godot projects
  with a `netwatchr.json` are listed but can't be built or started yet: that is step 2 or later. The apps folder is only
  looked in for games until step 3.
  **Playtests keep 2 GB, all games together** (Claude's number, the same as recordings): the oldest sessions go first, never
  one from the last day or with a `pinned` file, checked at start, hourly, and by the CLI before it adds one. The cause of
  the 3 GB: nothing limited multiplayer sessions. Only folders named for a session's start are counted or deleted. The
  older limit of 20 single-player sessions per game counted every folder, a game's own test results too; now it doesn't.
- **2027-01-01 (0.24.0):** a settings file that can't be read is kept, as `settings.json.unreadable-<UTC time>` beside
  the new one, logged, and said in a bar in the window until it's closed. Before, NetWatchr started with the defaults
  without a word and the next save overwrote the file. One that can't be moved either (another program holds it open) is
  never saved over: that run's changes aren't kept, and the bar says so.
- **2027-01-01 (0.24.0):** a running CI build is never stopped for a newer push; one that hasn't started is replaced
  (Matt). Before, every push ran in full. The release job keeps its own group. Also fixed: the release job took any error
  from GitHub for "not released yet" and would have built a version already out (now only "release not found" counts),
  and `pack.sh` stopped at the CLI with NETSDK1129, since it named no framework. `ReleaseConventionTests` guards all three.

- **0.19.2 (2026-12-24):** sessions nobody started no longer show. A killed game can't delete its session file, so when
  Windows gave its id to some other program, NetWatchr listed that program as the game for as long as it ran. That is
  also where 0.19.1's repeated id came from. A file now counts only if the process with its id was already
  running when the game wrote it (`startedUtc`). The files are still never deleted: they're the game's.

- **0.19.1 (2026-12-24):** a process id reused within one session no longer closes NetWatchr (Matt clicked a session's
  heading: "Can't have my tools crashing"). Hours of overlapping test runs were one session, Windows gave two of its
  clients the same id, and the Sessions page named its rows by session and id: it stopped refreshing, then a click
  closed the app. The 2026-12-14 fix covered only an id reused by a later session. A row is now its process
  (`ProcessState`), so an id can repeat anywhere. Also: a session ends even if another game now has one of its ids, and
  an ended process no longer shows the log, folder or Restart of the newer process with its id.

- **0.23.0 (2026-12-28):** nor can a Unity build (a Unity test run had taken 207 GB; Matt: "If they both need it for Unity, add
  it"). The editor, and each process it starts, may commit 40 GB (`EditorLimits`); one that reaches it isn't run again and
  its log is kept in the game's `Logs/memory-stops/`. No time limit, since a first import takes long. What it leaves running
  stays: Unity's license helper serves every Unity on the machine. A build says the most memory it took. And a game whose
  player settings have Burst off is built with `--burst-disable-compilation`, since Burst can only crash there (IN-163542);
  one that ships with Burst keeps it.

- **0.22.0 (2026-12-27):** an Unreal compile can't take the machine with it (one cl.exe had held 245 GB; Matt: "I want to
  make sure Netwatchr can't do that either"). The same limits as the games' own scripts: 16 GB for each process, 30 minutes,
  one more try only when the compiler itself broke. A server's script keeps its own limits, since it prepares content too,
  and Unity's builds have none: its editor compiles and prepares content in one process.

- **0.21.0 (2026-12-27):** single player on a dedicated server (Matt: "If I click single player, I expect to connect to
  that as my server. It should use the same interface as multiplayer but the server is started alongside it"). A game asks
  for it in its `netwatchr.json` (`"singlePlayer": "server"`), so games that run by themselves are unchanged. NetWatchr
  starts the server and one client, and stops the server when the game closes; before, each game had to start its own.

- **0.20.0 (2026-12-26):** an Unreal game's dedicated server is a Linux one in a container, like a Unity game's (Matt:
  "No server should ever be Windows"). Build makes it too, with the game's own `scripts/build-server.ps1`, and a start
  without Docker or without that build is refused with the reason, as for Unity. Canceling a start removes the container.

- **0.19.0 (2026-12-24):** Unreal games (Matt: "Is there any way you can wire it into NetWatchr so I don't have to run
  scripts to play it?", "Don't break unity functionality"). An Unreal project with a `netwatchr.json` is found, built,
  played, launched and checked as a Unity one is; only the engine's part is new (TECHARCH, "Unreal games"). The game
  brings the same telemetry, so the Sessions page and the check needed nothing. **Stop all now quits a single-player
  game too**, of either engine: asked with `app.quit`, killed after ten seconds. Build first starts as Development for
  an Unreal game, since it has no build to pick up. The network check says "its log", not "its Unity log".

- **0.18.0 (2026-12-21):** games are found and say what they are (Matt: "how can we make it so it autodiscovers games
  and their config/settings?"). A game is a Unity project with a `netwatchr.json` (`GameManifest`): NetWatchr finds
  them beside the games it lists and in `GameRoots` (`GameDiscovery`; the app at start and on Reload, the CLI's new
  `games` command), and a removed game stays removed (`RemovedGames`). Only a manifest makes a project a game, so old
  projects with Odd Acre's telemetry don't flood the list. The network check's gameplay rules (same world, actions
  confirmed, own inventory, flip-flops, belongings, Bound items, swings) run only when the manifest turns them on, so
  a different kind of game isn't failed for events it never logs; the summary names the rules run. The manifest can
  also name the tooling namespace and the player's window size. No more prototype framing (Matt: "a single project
  with phases"): the template's fallback tooling namespace is `OddAcre.Template.Tooling` (the template is now
  `unity-game-template`), and tests use neutral game names.

- **0.17.0 (2026-12-21):** a design pass (Matt: "do a UI/UX design pass on NetWatchr", by his stack's house look).
  NetWatchr wears Darkroom, as Modelr and Klakr do: always dark, one blue (`#2563EB`) for actions and where you are,
  Inter for text and Space Grotesk (bundled, OFL) for titles, a side rail with Sessions and Games instead of tabs, and
  the app's own state (recording, updates) in a card at the rail's foot instead of a status bar. Gauges and flags are
  cards with small-caps labels (flags say when nothing is flagged), events and output are dense one-line logs in a
  well, commands are cards, and the Games page puts Play first and Build below it. Its single-player help no longer
  says sessions go in the game's `Logs/playtests` (wrong since 0.15.0). `ScreenshotTests` renders the main screens to
  PNGs when `NETWATCHR_SHOTS` names a folder, for the next review. Avalonia 12.2.2.

- **0.16.0 (2026-12-20):** a watched single-player session's player writes its log straight into the session's folder
  (`-logFile <session>\player.log`; its background server's log goes beside it), so a session's logs and screenshots
  are in one place while it runs, not split between Unity's LocalLow folder and NetWatchr's. Each session's heading has
  a Folder button that opens its folder (Matt: "a button to NetWatchr that opens the session's folder").

- **0.15.0 (2026-12-20):** playtest sessions live in NetWatchr's data folder, keyed by the game's product name
  (`%APPDATA%\NetWatchr\App\playtests\<product>\`), never in the game's project folder (Matt: "I should be able to blow
  away the repo, reclone it somewhere else on the machine, and NetWatchr shouldn't even notice"). Every session is a
  folder (single player: `session.log`, `player.log`, `server.log`); the game is told it with `-session` and saves its
  screenshots there; headless checks log there too. Old sessions move over once when a game loads. A game whose folder
  has gone keeps its name (the settings remember it), and its new clone takes its place when added.

- **0.14.0 (2026-12-19):** a game's tooling namespace is read from its assembly definitions instead of assumed to be
  the template's `OddAcre.Proto` (Firefly Row names its assemblies `OddAcre.FireflyRow.*`; Matt, 2026-12-19). The build
  method and the telemetry assembly follow it; a project without exactly one `*.Telemetry` assembly builds as before.
- **0.13.2 (2026-12-18):** a server is flagged "below its tick rate" under 57 fps (5% under its 60 Hz tick), not
  under 60: a frame rate read over a quarter second wobbles to 59.8 on a server that's keeping up, and proto-netcore's
  3-hour soak was flagged every 10 seconds for its last 5 minutes while the server held 60 throughout.
- **2026-12-13:** M5 part 2: `play` is the template's play.ps1 in C# (`PlaySession`, `PlayRules`; `PlayRecords`): build
  (development for a networked game, release otherwise, IL2CPP on request), start in a 1600x900 window, show the
  gameplay lines and errors live, save the session in the game's Logs/playtests/ (header, lines, player and server
  logs; the newest 20 kept); `--headless` is Claude's start check. The app's Games page has Play. The template's
  build.ps1 stays for its release and IL2CPP workflows: the one place the build steps still exist twice.

- **2026-12-13:** M5 (Matt): the prototypes' CI downloads `netwatchr-cli` from a NetWatchr release (a zip on each
  release, pinned to a version, so a NetWatchr change reaches CI only when the pin moves); on Matt's machine a script
  in each prototype runs the CLI installed beside the app (no PATH change). `check` is the network check in C#
  (`NetworkCheck`: net-check.ps1's eight rules, each proven by breaking it). Part 1 retires play-net.ps1, net-check.ps1
  and the probe library; part 2 moves play.ps1 (single player in every prototype: IL2CPP, seeds, the live console).

- **2026-12-13:** v0.4.2 fixes a crash on clicking a session's heading (the list's rows were rebuilt while the ListBox
  was still handling the click; Avalonia then read its selection out of range). Headings toggle through their own
  button; tests click through the real window; anything unhandled is logged ("Crash: ...") before the app closes.

- **2026-12-13:** After the M4 playtest (Matt): a choice is a row of buttons (one click runs a one-choice command); a
  range is a slider that snaps to its step, with preset buttons for the values tested most and a box for any exact
  value, so a test can be repeated ("one test is 99 ms and the next one is 101 ms"); emulation's ranges widened for
  extremes (latency 1000 ms, jitter 200 ms, loss 50%), F1's sliders the same. Each sample carries the game's current
  settings, so the controls follow a change made in F1. A server runs its own server commands (the playtest's
  refused gather.mode); only a command about a player's own things needs a client.

- **2026-12-13:** M4: a game describes its command table in its hello (where each command runs, `server` or `here`,
  and its whole-number arguments with ranges and defaults); NetWatchr builds its controls from that and sends
  nothing else, and the game refuses an undeclared argument or one out of range. proto-netcore's table gains
  `net.emulate` (a client's latency, jitter and loss, F1's sliders) and `diag.smoothness` (its smoothness logs; an F1
  toggle too). What only applies when a process starts (clients, bots, headless, the build) is changed with Relaunch.

- **2026-12-13:** After the M3 playtest (Matt): a session's heading is its own row, clicked to collapse or expand it,
  and a session folds away by itself once it has ended (a choice Matt made stands); a restarted process is selected
  once it's live; every action taken in the window is logged ("User: ..."), so a playtest shows what was tried. The
  server outliving its clients is intended (a dedicated server; clients can rejoin). The tree that fell again on a
  restarted client was the game's: a client joining after a fall plays the whole fall (proto-netcore, fixed in 2b).

- **2026-12-13:** M3 (Matt): games are folders Matt adds (a folder picker), read from their own project files; NetWatchr
  builds in C# now (`GameBuilder`: the template's `build.ps1` rules, Burst retry included), so the build logic exists
  twice (C# and the template's PowerShell) until the CLI replaces the scripts in CI (M5). Launched processes write
  into the game's `Logs/playtests/<UTC>-net/`, as `play-net.ps1` does, so a playtest is read the same way. Closing
  NetWatchr leaves launched games running (they're independent processes; Stop all first to end them). A maximized
  window is saved on the monitor it's maximized on (Matt found it coming back on the primary).

- **2026-12-13:** After the M2 playtest (Matt): settings persist like his other apps (window placement, pane width);
  events and flags read oldest first with the newest at the bottom, kept scrolled there; a disconnect the other end
  closed (a player leaving) is info, not a warning.

- **2026-12-13:** One logic, two presentations: Core and Platform hold all behavior; the App and the CLI only present
  it, so neither can be right while the other is wrong. C#, not PowerShell: no script is wrapped as a command;
  PowerShell only where nothing else can do it, and then as a tested module behind an interface (Matt). The
  prototypes' play and check scripts are replaced by this logic (M3, M5), not wrapped.

- **2026-12-13:** The game side speaks TCP with one JSON object per line, not WebSocket as first planned: Unity's
  runtime has no WebSocket server that works under both Mono and IL2CPP without a package, the only client is
  NetWatchr, and lines are readable from PowerShell for checks. Each process reports for itself (server, each
  client); NetWatchr connects to each. A command reaches a game only as its F1 panel would send it from that
  process: a client sends it to the server through its player, and a server alone (no player) refuses it.

- **2026-12-13:** Release 0.1.0 now and 0.1.1 right after, so installing and updating are proven before
  any features (Matt). Recordings keep the newest 50 sessions or 2 GB, whichever comes first, oldest deleted
  first; pinned sessions are never deleted. Adjust if data we need goes missing (Matt).

- **2026-12-13:** Logs and recordings are split into targets by what they hold (Matt), so finding something
  means reading one small file, not searching a large one. NetWatchr's own log stays one file (it is small);
  each recorded session gets a file per process and per kind (M2), and the game side writes its own
  categories the same way (M1). Spectre's `Color.Grey` needs no exception: the shared word list leaves
  `grey` out on purpose, as StreamWall's does.

- **2026-12-13:** Set up like StreamWall (Matt's newest app). MIT under Odd Acre Studios (Matt's other apps
  are in his personal account). Matt's email in public commits is fine for now. CLI on Spectre.Console.Cli;
  its British-spelled names, if any reach our code, get exceptions in the US-English check (Matt). Wrapper
  scripts or a `netwatchr` alias for the CLI: decided later, likely when the real game exists.
- **2026-12-13:** The server is the source of truth for the world and the connections; each client reports
  only client-only numbers, labeled (Matt).
- **2026-12-13:** NetWatchr is the launcher and manager too, not only a viewer: it replaces the play scripts
  for Matt (Matt). The scripts stay until the CLI covers CI's needs (M5).
- **2026-12-12:** Commands only through the game's command table, like F1 (Matt: "no back-door business").
