# Cancel World Load

A Space Engineers client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar). If you click the wrong world, hold **Escape** on the loading screen and you go straight back to the main menu. There's no extra dialog and no extra click.

## What it does

The top of the loading screen says **"Hold Escape to cancel loading"**. Hold the key for half a second (adjustable) and loading stops at the next safe point:

| When you cancel | Where loading stops |
|---|---|
| Before the save is read | At once, nothing has loaded |
| While mods, scripts and definitions load | Before any entities are created |
| While entities load | Right after the entity step |
| After that | Right after loading finishes, before the game starts |

A small "Loading cancelled" note then closes by itself.

- **The world is not saved.**
- **Continue still opens the world you played before**, even after a cancelled server join. (The game records a server as the Continue target as soon as you click Join; the plugin puts the old target back.)
- A quick tap doesn't cancel unless you set the hold time to 0, so a reflexive Escape press won't throw away a long load.
- Key presses are ignored while the game window isn't focused.
- The plugin leaves the main menu's Inventory screen alone, even though it uses a loading screen too.

## Settings

Plugins menu → Cancel World Load:

- Cancel with a key (on)
- Cancel key (Escape). Ctrl, Alt and Shift must match the binding.
- Hold time, 0 to 3 s (0.5 s). 0 cancels on a tap.
- Show hint (on)

## How it works

- **Key watcher** (`LoadAbort.cs`): while a world loads, the game turns its own input off and runs the load on the main thread. So a timer thread reads raw key states every 30 ms through `MyVRage.Platform.Input2.GetAsyncKeyStates` (Windows: `GetAsyncKeyState`, Linux compat: the SDL key buffer). It measures how long the key is held, so a hold that ends during a long step still counts.
- **Safe points** (`Patches/LoadingScreenPatches.cs`): the cancel throws a `MyLoadingException` on the main thread. This happens at the start of `MySession.Load` / `LoadMultiplayer`, at the start of `LoadWorld`, right after `MyEntities.Load`, or right after the loading action returns. These are all places where the game can already fail a load. The loading screen catches the exception exactly as it would for a broken save.
- **No error box**: for a cancel, `OnLoadException` is replaced by the game's own `UnloadOnException(true)` (unload, then main menu) plus the self-closing note. Once the cancel has fired, any load failure counts as the cancel, because game code can wrap or replace the exception on its way out. Genuine load errors still show the game's normal error box.
- **Continue target** (`LastSessionGuard.cs`): before the game writes `LastSession.sbl`, the old file is copied. A cancel puts it back, and a completed load drops the copy.
- **Robust to game updates**: each patch class is applied on its own (see `Plugin.Init`). If an update breaks one hook, the rest keep working and the failure is written to the game log.

## Building

This project uses the [client plugin template](https://github.com/CometWorks/client-plugin-template). Set `Bin64` and `Pulsar` in `Directory.Build.props.user`, then build it. The build deploys the plugin to Pulsar's `Local` folder. You can also add this folder in Pulsar as a Development Folder and let Pulsar compile it. `AllowUnsafeBlocks` is required (already set), and Pulsar's compiler allows it.

## Limitations

- A step that is already running can't be interrupted: script compiling, a planet's voxels, a large entity batch. The cancel waits for that step to finish.
- Multiplayer cancels drop the connection, like a failed join. They need more in-game testing.
- If the game ever stores the Continue target in the cloud (a console setting), only the local copy is restored.
- Text is English only.
- Not yet tested in game.

## Reporting bugs

Open an issue on this repository. Include the lines containing `CancelWorldLoad` from your newest `SpaceEngineers_*.log` (in `%AppData%\SpaceEngineers`).
