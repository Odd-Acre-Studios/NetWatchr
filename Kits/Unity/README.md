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

It compiles only in the editor and in development builds. A release has none of it.

## Play a built game

`netwatchr-cli drive <game> "<steps>"` starts the last development build with a real window on a Windows desktop that is never shown,
silent, and with its saves in the run's own folder. It stops at the first step that fails. Exit code 0 means that every step worked.

| Step | Does |
| --- | --- |
| `click "New game"` | Waits up to 5 seconds until the words can be seen and clicked, moves the mouse there and clicks. Then `right` or `middle`. When no words change and the game logs no event in the second after it, the answer says so instead of `ran` |
| `click 500 300`, `point 500 300` | At a place, in thousandths of the picture from its top left |
| `key w 1500`, `key shift+w 1500` | Presses, holds for so many milliseconds, lets go |
| `type Ann` | Writes into the text field that has the focus |
| `pad a`, `pad rt 800`, `stick left 0 100 800` | A gamepad's button, a trigger (`lt`, `rt`) pulled all the way, and a stick: across and up from -100 to 100, for so long |
| `see "Hello"`, `gone "Loading" 60` | Waits for words to appear or to go, 20 seconds unless it says otherwise |
| `wait 2`, `wait ui.opened screen=title 30` | Waits for a time, or for one of the game's events since the last thing done. A field that is true or false is written `yes` or `no` |
| `shot the title` | A picture. All of them end up on one sheet |
| `money.give amount=5` | One of the game's F1 commands, to set something up. It proves nothing about playing |

A click on words fails, and says why, when they aren't on the screen, or are disabled, covered, hidden behind a plain color (a black
fade, even one that lets the mouse through), take no click, or stand on two things. When a heading says the same as a button, the button is meant.
Typing fails when no text field has the focus.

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

- Drag, turn the wheel, or look around with the mouse.
- Hold a stick or a key until something happens: each one is held for a time.
- Hold the game still, or keep it up between two lists of steps.
- Type in play tests in the editor: it needs a built game with a window.
- Play a release build, a server build, or anything on Linux or a Mac.
- Keep `PlayerPrefs` apart: they are in the registry, so a driven game shares them with a played one. What Unity remembers there about
  the window is put back after a run, unless two runs of one game overlap or NetWatchr is killed.
- Notice a fade made of a picture or drawn by a shader: only a plain color counts as hiding something.
- Show what a game does when it loses the focus: nobody has clicked on its window, so the kit tells the game not to mind.
