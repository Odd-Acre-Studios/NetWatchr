# NetWatchr design

All dates in this file are UTC (YYYY-MM-DD).

## What it is

One window for running and watching an Odd Acre networked game while it is built: the server and every
client, their connections and round trips, the server's tick health, the gameplay events, and the controls
the game's F1 panel has. It replaces the play scripts and the terminal windows they open, and gives the
debugging that networked games need a single place.

## Who uses it

- **Matt,** playtesting and debugging: start a server and clients, watch them, change things live.
- **Claude and CI,** through `netwatchr-cli`: the same launches and checks with no window, and recorded
  sessions to read afterward.

## What it shows and does (by milestone; `workplan.md`)

- **Sessions (M2):** every game process started on this machine in a development build, found through a
  session folder each one registers in. The server is the source of truth for the world and the
  connections; each client adds only what only it knows (frame rate, its wait for a swing's outcome, its
  network emulation), labeled as the client's.
- **Warnings (M2):** round-trip spikes, a server falling behind its tick rate, errors, disconnects.
- **Recording (M2):** every session to disk, so a playtest can be read afterward from the same data. One
  folder per session, split by what it holds rather than one big log: a file per process (server, each
  client) and per kind (gameplay events, network metrics, commands run, warnings and errors), plus a summary
  of the session. Machine-readable kinds are JSON lines, so a question ("every refused swing", "round trips
  over 200 ms") reads one small file.
- **Launcher (M3):** pick a game, build it (development or release), start a server and clients (windowed or
  headless, labels, bots, latency), tile the windows, stop or restart any of them, open its log.
- **Games (0.18.0; Unreal since 0.19.0):** a game is a Unity, Unreal or Godot project with a `netwatchr.json` at its root.
  NetWatchr finds games on its own, in the games folder and the apps folder named in its settings; one whose
  folder is gone is dropped. Right-clicking a game hides or unhides it, and the list filters by state. Godot games are only listed so far. The file says which gameplay rules of the network check apply to the game (the generic ones always do),
  and can name its tooling namespace and its window size. `netwatchr-cli games` lists what it finds.
- **Live controls (M4):** the game's command table (what F1 can do), each client's latency and loss, and
  diagnostic toggles, without a restart. Settings that need one (tick rate, development or release build)
  say so, and NetWatchr does the restart.

## Privacy and safety

- Localhost only. The game side exists only in development builds; release builds do not contain it.
- Commands go only through the game's command table: NetWatchr can do nothing F1 cannot.
- Logs are redacted (user folders, emails, LAN addresses, secret-shaped values). The repository is public and
  scanned by gitleaks before every commit and in CI.

## Known limitations

- Windows only, like the games' builds.
- An Unreal game is played from its project with the engine's editor program, in a development build. `build` also packages it as players get it, and
  its release, but a session never runs those.
- Unsigned builds (like Matt's other apps): Windows SmartScreen warns on first install.

## Negative effects considered

- **A second way to launch the game could drift from the first.** The launch logic lives in one place, in C#
  (Core and Platform), used by the app and the CLI alike; the PowerShell play and check scripts are replaced by it,
  not wrapped (M3, M5).
- **A telemetry port is an opening into the game.** Localhost only, development builds only, and only the
  command table: the same powers a person at the keyboard has.
