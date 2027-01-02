# The Unreal kit

Everything NetWatchr needs inside an Unreal game: telemetry, a player's hands (mouse, keyboard, gamepad) and pictures. NetWatchr
installs it and the game never changes it. What a game needs different is changed here, for every game. It works like the Unity
kit (`../Unity/README.md`): the same steps, the same names, the same commands. What differs is under "Not the same as in Unity".

Tested with Unreal 5.9 on Windows, with an interface made in Slate and with Enhanced Input.

## Put it in a game

```bash
netwatchr-cli kit install <game>     # writes Plugins/OddAcreNetWatchr, and nothing else. Commit it with the game
netwatchr-cli kit check <game>       # fails when it was changed or isn't this NetWatchr's
```

Unreal compiles it into `Binaries` and `Intermediate` inside that folder. Git should ignore both, and `kit check` does.

1. In the `.uproject`, so that no release has it:

   ```json
   { "Name": "OddAcreNetWatchr", "Enabled": true, "TargetConfigurationDenyList": [ "Test", "Shipping" ] }
   ```

2. In the `Build.cs` of the module that starts it, for the same reason. In a release the kit refuses to compile:

   ```csharp
   if (Target.Configuration != UnrealTargetConfiguration.Shipping && Target.Configuration != UnrealTargetConfiguration.Test)
   {
       PrivateDependencyModuleNames.Add("OddAcreNetWatchr");
   }
   ```

3. Start it once, as early as the game knows its role, inside `#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST`, and keep what comes back for as long as the game runs:

   ```cpp
   #include "GameKit.h"

   OddAcre::NetWatchr::FKitGame Game;
   Game.Role = TEXT("local");
   Game.SavesTo = Saves;
   Game.Commands = {...};
   Kit = OddAcre::NetWatchr::FGameKit::Start(MoveTemp(Game));
   if (Kit) { Kit->Event(TEXT("ui.opened"), {{TEXT("screen"), TEXT("title")}}); }
   ```

   `Role` is `server`, `client`, `host` or `local`. `Commands` are the game's F1 table, each with the function that runs it. `Read` and `Seconds` can be left out.
4. Read `-saveFolder=<folder>` in the game itself, in every build, and save there and nowhere else. `SavesTo` is the folder the
   game **really** uses, not the argument again: NetWatchr compares them before the first step and won't play a game that saves elsewhere.
5. Take `app.quit` out of the game's commands. The kit has it, and refuses a table that has it too.
6. Delete the game's own telemetry.

`netwatchr-cli build` looks at every program it makes: a release that has the kit in it fails, and so does a development game that should have it and hasn't.

A game that starts its own server with the engine should give that one `-Multiprocess -MultiprocessSaveConfig` too, as NetWatchr gives the game. Otherwise it waits for as long as any other game is being built.

## Play a built game

`netwatchr-cli drive <game> "<steps>"` starts the last development build, drawn off the screen: it has no window at all and no sound, and its saves are in
the run's own folder. With `--package` it plays the game that `build --only package` made instead. The steps, `--stay`, `--more` and `--quit` are
in `../Unity/README.md`.

What the hands do enters the game where Windows would hand it over, in Slate, and so goes through the game's bindings, its interface and whatever lies in the way.
They only work in a game without a window that `drive` started: there, Unreal has no pointer but its own. In any other the kit refuses.

A click on words fails, and says why, when they aren't on the screen, or are disabled, covered, hidden behind a plain color, take no click, or stand on two things.
Words that take no mouse are judged with the mouse over them, since an interface may take it only then.

**What the game has to do for that:**

- Disabled is what Slate calls disabled: `IsEnabled`. A button that is only gray by the game's own style can be clicked, as it can by a player.
- `press` knows the actions of Enhanced Input by their asset's name, with or without `IA_`, on the key they have now. A `move` needs its part: `up`,
  `down`, `left`, `right`, or `positive` and `negative` when it goes one way and back.
- Leave `Slate.EnableGlobalInvalidation` off, and no words inside an `SInvalidationPanel` or a `SRetainerWidget`: Slate doesn't paint those each frame, and the
  kit sees what is painted.

## Not the same as in Unity

- `FGameKit::Start` doesn't throw: Unreal games are compiled without exceptions. It writes an error in the log and returns null.
- `drive --release` is refused. A release is one program, and nothing can be put beside it. The closest is `--package`.
- The hands aren't there for a game's own engine tests yet: those run in the editor, which has the real mouse.
- An interface that one widget paints by itself has words, and they can be clicked. But Slate doesn't know a button in it from a heading, or a disabled one from any other.
  A click there that does nothing isn't refused. The answer says that no words changed and the game logged no event.
- Slate doesn't say whether a box of the game's own answers to a click, so clicking its words is allowed, unless it fills the screen. Unity's UI Toolkit is the same.

## What it can't do yet

- Drag, turn the wheel, click twice as one, or repeat a key that is held, as Windows does for letters.
- Hold the game still.
- Play a game that is only played on a server, or anything on Linux or a Mac.
- Use actions of the old input system, or ones that need more than one key at once.
- Notice a fade made of a picture or a material: only a plain color counts as hiding something.

Not tried: widgets made in UMG (they are Slate underneath), and the CommonUI plugin.
