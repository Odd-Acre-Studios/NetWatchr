# The Unity kit

Everything NetWatchr needs inside a Unity game: telemetry, a player's hands (mouse, keyboard, gamepad) and pictures. NetWatchr
installs it and the game never changes it. What a game needs different is changed here, for every game.

Tested with Unity 6000.7.0f1, Input System 6.7.0, uGUI 2.7.0 and Newtonsoft Json 3.2.2, on Windows, with Mono.

## Put it in a game

```bash
netwatchr-cli kit install <game>     # writes Packages/com.oddacre.netwatchr, and nothing else. Commit it with the game
netwatchr-cli kit check <game>       # fails when it was changed or isn't this NetWatchr's
```

1. Add `OddAcre.NetWatchr.Kit` to the references of the assembly that starts the game's own telemetry today.
2. Start it once, as early as the game can, inside `#if UNITY_EDITOR || DEVELOPMENT_BUILD`:

   ```csharp
   GameKit? kit = GameKit.Start(new KitGame(role, savesTo, commands, run) { Label = label, Read = read, Seconds = seconds });
   kit?.Event("ui.opened", ("screen", "title"));
   ```

   `role` is `server`, `client`, `host` or `local`. `commands` and `run` are the game's F1 table. `Label`, `Read` and `Seconds` can be left out.
   It is null when telemetry is off, and it throws what a wrong argument or a taken port throws.
3. Read `-saveFolder <folder>` in the game itself, in every build, and save there and nowhere else. `savesTo` is the folder the
   game **really** uses, not the argument again: NetWatchr compares them before the first step and won't play a game that saves elsewhere.
4. Take `app.quit` out of the game's commands. The kit has it, and refuses a table that has it too.
5. Delete the game's own telemetry assembly.

What the game logged before it had the kit can be sent afterwards with its own time, which is a time of `Seconds`: `kit.EventAt(seconds, "game.awoke")`.

It compiles only in the editor and in development builds. A release has none of it.

## Play a built game

`netwatchr-cli drive <game> "<steps>"` starts the last development build with a real window on a Windows desktop that is never shown,
silent, and with its saves in the run's own folder. It stops at the first step that fails. Exit code 0 means that every step worked.

| Step | Does |
| --- | --- |
| `click "New game"` | Waits up to 5 seconds until the words can be seen and clicked, moves the mouse there and clicks. Then `right` or `middle`. When no words change and the game logs no event in the second after it, the answer says so instead of `ran` |
| `click 500 300`, `point 500 300` | At a place, in thousandths of the picture from its top left |
| `key w 1500`, `key shift+w 1500` | Presses, holds for so many milliseconds, lets go |
| `type Ann` | Writes into the text field that has the focus. When nothing comes of it, the answer says so, as for a click |
| `pad a`, `pad rt 800`, `stick left 0 100 800` | A gamepad's button, a trigger (`lt`, `rt`) pulled all the way, and a stick: across and up from -100 to 100, for so long |
| `turn 300 0 1500` | The mouse turns for so long: across and down in pixels a second, up is less than zero |
| `press confirm`, `press move:up pad 400` | One of the game's `InputAction`s by its name, on whatever key, mouse button or gamepad button it is set to now. One made of parts (`move`) needs the part |
| `hold key shift+w`, `hold pad rt`, `hold stick left 0 100`, `hold mouse right`, `hold turn 300 0`, `hold action run` | The same, but it stays so while the next steps go on |
| `let go`, `let go stick left` | Everything held, or one thing |
| `see "Hello"`, `gone "Loading" 60` | Waits for words to appear or to go, 20 seconds unless it says otherwise |
| `wait 2`, `wait ui.opened screen=title 30` | Waits for a time, or for one of the game's events since the last thing done. A field that is true or false is written `yes` or `no` |
| `shot the title` | A picture. All of them end up on one sheet |
| `money.give amount=5`, `place.go place="The Old Mill"` | One of the game's F1 commands, to set something up: a number, or an option's name when the game gives the argument `Options`. It proves nothing about playing |
| `server place.go ...`, `server wait <event>` | The same two on the server: the one the game started by itself, or the one of `--players` |
| `player1 click "Play"`, `all shot both` | Who does it, when several play on a server (only Unreal so far, see its guide) |

A last step may quit the game, such as a click on its own "Quit". When the game closes by itself before that, or ends with an error, the run fails.

A click on words fails, and says why, when they aren't on the screen, or are disabled, covered, hidden behind a plain color (a black
fade, even one that lets the mouse through), take no click, or stand on two things. When a heading says the same as a button, the button is meant.
Typing fails when no text field has the focus.

### On an earlier run's saves

`--from last` goes on where this game's last driven run ended, and `--from <folder>` where any other did: it starts with a copy of its saves, so the
earlier run stays as it was and can be gone on from again. A folder of your own works too, when the saves are in a folder `saves` inside it.
Unity keeps a game's settings in the registry, so those aren't part of it. A run that is still being played is refused.

### A game that stays up

```bash
netwatchr-cli drive <game> ["<steps>"] --stay    # keeps running for as long as the game is up: start it in the background
netwatchr-cli drive <game> "<steps>" --more      # as often as needed; prints its pictures and a sheet of them
netwatchr-cli drive <game> --quit                # comes back once the game is gone
```

What is held stays held between two lists, and events since the last thing done still count. A step that fails ends its own list, and the game stays up. It quits
by itself after 30 minutes without being asked anything (`--idle`), and when the `--stay` command ends, however that ends. `--name` keeps several of one game apart.

### A release build

`--release` plays the last release that `build --release` made, which has no kit. NetWatchr copies it to the run's folder, compiles the kit against the
copy's own files and puts it beside them. The game's own files are the release's, byte for byte, but for two lists in which Unity looks up what to load. The release itself isn't touched.
It can press, see and take pictures. It has no F1 commands and no events to wait for: wait for words instead. A release made with IL2CPP can't be played this way.
It has to read `-saveFolder` too. NetWatchr keeps a copy of the player's own saves while it plays, and stops and says so when one of them changes.

**What the game has to do for that:**

- Disabled is what Unity calls disabled: `SetEnabled(false)` in UI Toolkit, `interactable = false` in uGUI. A button that is only gray by the game's own style
  can be clicked, as it can by a player.
- UI Toolkit doesn't say whether a box of the game's own answers to a click, so clicking its words is allowed, except on a container that fills the
  screen. To click anywhere ("click to start"), click a place.

## The same hands in a game's play tests

```csharp
using Hands hands = new Hands();
yield return hands.Click("New game");
yield return Hands.See("Who are you?");
```

They work in the editor in batch mode, without a window. A failure throws `HandsFailedException`, which fails the test.

## What it can't do yet

- Drag, or turn the wheel.
- Hold the game still.
- Press an action whose binding needs more than one key at once: `hold` one and press the other.
- Type in play tests in the editor: it needs a built game with a window.
- Play a release made with IL2CPP, a server build, or anything on Linux or a Mac.
- Keep `PlayerPrefs` apart: they are in the registry, so a driven game shares them with a played one. What Unity remembers there about
  the window is put back after a run, unless two runs of one game overlap or NetWatchr is killed.
- Notice a fade made of a picture or drawn by a shader: only a plain color counts as hiding something.
- Show what a game does when it loses the focus: nobody has clicked on its window, so the kit tells the game not to mind.
