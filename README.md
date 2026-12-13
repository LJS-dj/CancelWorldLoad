# Cancel World Load

A Space Engineers client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar). If you click the wrong world, hold **Escape** on the loading screen and you go straight back to the main menu. There's no extra dialog and no extra click.

## What it does

The bottom of the loading screen says **"Hold Escape to cancel loading"**. Hold the key for half a second (adjustable; the hint shows the hold progress) and loading stops at the next safe point:

| When you cancel | Where loading stops |
|---|---|
| Before the save is read | At once, nothing has loaded |
| During the load | At the next progress update, or at the next step: before entities, right after entities, at the end of the load |
| While waiting for the server, voxels or streaming after the load | On the next frame |

A small "Loading cancelled" note then closes by itself.

- **The world is not saved.**
- **Continue still opens the world you played before**, even after a cancelled server join. (The game records a server as the Continue target as soon as you click Join; the plugin puts the old target back, including the Steam Cloud copy when "save last session to cloud" is on.)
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

The loading screen works in two phases. First it runs the whole load on the main thread inside a try/catch (`RunLoad`). Any exception there takes the game's broken-save path: unload, then the main menu. After that it waits, ticking every frame, until the game, multiplayer streaming and voxels are ready.

- **Key watcher** (`LoadAbort.cs`): the game turns its own input off and blocks the main thread while loading. So a timer thread reads raw key states every 30 ms through `MyVRage.Platform.Input2.GetAsyncKeyStates` (Windows: `GetAsyncKeyState`, Linux compat: the SDL key buffer), and measures how long the key is held.
- **During the load** (`Patches/LoadingScreenPatches.cs`): the cancel throws a `MyLoadingException` at the next safe point:
  - the start of `MySession.Load` / `LoadMultiplayer`
  - the start of `LoadWorld`
  - right after `MyEntities.Load`
  - each progress update (`SetProgress`, on game versions that have it)
  - right after the loading action

  It only throws on the thread running `RunLoad`, while `RunLoad` is on the stack. The game also reports progress from parallel tasks, and once more right after `RunLoad` returns, outside its try/catch.
- **No error box**: for a cancel, `OnLoadException` is replaced by the game's own `UnloadOnException(true)` plus the self-closing note. Once the cancel has fired, any load failure counts as the cancel, because game code can catch it and throw its own exception instead. Genuine load errors still show the normal error box.
- **While waiting**: a postfix on the loading screen's `Update` calls the same `UnloadOnException(true)`, and marks the load as failed so the game doesn't start. On a server this drops the connection, like a failed join.
- **Held key after a cancel**: the key is usually still down when the main menu opens, and the game would read it as a new press. For Escape that opens the "exit the game?" prompt. Until the key is released, the game sees no new presses of it.
- **Continue target** (`LastSessionGuard.cs`): the game records what Continue loads in `LastSession.sbl`. Depending on the version and the kind of load, it writes that when you click Load or Join, or near the end of the load. The plugin keeps a copy of the record from after the last load that went through (or from before the first write it sees). A cancel puts that copy back, including the Steam Cloud copy and the in-memory override some versions check first.
- **Robust to game updates**: `Plugin.Init` applies each patch class on its own and writes failures to the game log. The cancel points are only applied if the quiet-cancel handler is in place, so a broken hook never turns a cancel into an error box. Members that differ between game versions (`SetProgress`, the cloud option) are looked up by name and skipped when missing.

## Building

This project uses the [client plugin template](https://github.com/CometWorks/client-plugin-template). Set `Bin64` and `Pulsar` in `Directory.Build.props.user`, then build it. The build deploys the plugin to Pulsar's `Local` folder. You can also add this folder in Pulsar as a Development Folder and let Pulsar compile it. `AllowUnsafeBlocks` is required (already set), and Pulsar's compiler allows it.

## Limitations

- A step that is already running can't be interrupted: script compiling, a planet's voxels, a large entity batch. The cancel waits for that step to finish.
- If the game is ready the very moment the load finishes, it may start before a cancel made in that same instant is seen.
- Multiplayer cancels drop the connection, like a failed join. They need more in-game testing.
- If the game ever stores the Continue target in the cloud (a console setting), only the local copy is restored.
- Text is English only.
- Not yet tested in game.

## Reporting bugs

Open an issue on this repository. Include the lines containing `CancelWorldLoad` from your newest `SpaceEngineers_*.log` (in `%AppData%\SpaceEngineers`).
