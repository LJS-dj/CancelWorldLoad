# Cancel World Load

A Space Engineers client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar). If you click the wrong world, hold **Escape** on the loading screen and you go straight back to the main menu. There's no confirmation dialog and no extra click.

## What it does

The bottom of the loading screen says **"Hold Escape to cancel loading"**. Hold the key for half a second (adjustable; the hint shows the hold progress) and loading stops at the next safe point:

| When you cancel | Where loading stops |
|---|---|
| Before the save is read | At once, nothing has loaded |
| During the load | At the next progress update, or at the next step: before entities, right after entities, at the end of the load. While entities load or a save runs, right after it |
| While waiting for the server, voxels or streaming after the load | On the next frame |

A small "Loading cancelled" note then closes by itself.

- **The world is not saved.**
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
  - each progress update (`SetProgress`, on game versions that have it), except inside `MyEntities.Load` and `MySession.Save`
  - right after the loading action

  It only throws on the thread running `RunLoad`, while `RunLoad` is on the stack. The game also reports progress from parallel tasks, and once more right after `RunLoad` returns, outside its try/catch. `MyEntities.Load` and `MySession.Save` (a campaign start saves during the load) report progress inside their own try/catch, which would swallow the cancel and skip their cleanup. So no cancel is thrown inside them; it happens right after them instead.
- **No error box**: for a cancel, `OnLoadException` is replaced by the game's own `UnloadOnException(true)` plus the self-closing note. Once the cancel has fired, any load failure counts as the cancel, because game code can catch it and throw its own exception instead. Genuine load errors still show the normal error box.
- **While waiting**: a postfix on the loading screen's `Update` calls the same `UnloadOnException(true)`, and marks the load as failed so the game doesn't start. On a server this drops the connection, like a failed join.
- **Safety net**: if a cancel thrown into the load is still swallowed by game code and the load goes on, the world is left the same way at the end of the load, before the game starts.
- **Held key after a cancel**: the key is usually still down when the main menu opens, and the game would read it as a new press. For Escape that opens the "exit the game?" prompt. Until the key is released, the game sees no new presses of it.
- **Robust to game updates**: `Plugin.Init` applies each patch class on its own and writes failures to the game log. The cancel points are only applied if the quiet-cancel handler is in place, so a broken hook never turns a cancel into an error box. The per-progress cancel point is only applied if the hooks that keep it out of `MyEntities.Load` and `MySession.Save` are in place. Members that differ between game versions (`SetProgress`) are looked up by name and skipped when missing.

## Building

This project uses the [client plugin template](https://github.com/CometWorks/client-plugin-template). Set `Bin64` and `Pulsar` in `Directory.Build.props.user`, then build it. The build deploys the plugin to Pulsar's `Local` folder. You can also add this folder in Pulsar as a Development Folder and let Pulsar compile it. `AllowUnsafeBlocks` is required (already set), and Pulsar's compiler allows it.

## Limitations

- A step that is already running can't be interrupted: script compiling, a planet's voxels, loading the entities, a save. The cancel waits for that step to finish.
- If the game is ready the very moment the load finishes, it may start before a cancel made in that same instant is seen.
- Multiplayer cancels drop the connection, like a failed join.
- With [Seamless Client](https://github.com/Casimir255/SeamlessClient) installed, server joins use its own loading screen, so there is no hint and no cancel while joining a server. Single player loads are not affected.
- After a cancel, the main menu's Continue button may show the world you cancelled. The plugin doesn't change the Continue target.
- Starting a scenario or campaign: the game copies it into your saves before the loading screen opens, so after a cancel that copy (named after the scenario and the date) can still show up under Load Game. You can delete it there.
- Text is English only.
- Tested in game: cancelling single player loads, scenario starts and server joins (early, mid-load and near the end), on Windows with both of Pulsar's runtimes (Interim on .NET 10, Legacy on .NET Framework 4.8). Not tested yet: Linux.

## Reporting bugs

Post in the plugin's release thread on the [Pulsar Discord](https://discord.gg/z8ZczP2YZY), or open an issue on this repository. Include the lines containing `CancelWorldLoad` from your newest `SpaceEngineers_*.log` (in `%AppData%\SpaceEngineers`). A cancel also shows up in that log as `Error during loading session: ... Loading cancelled by the player with the Cancel World Load plugin`; that line is expected and not a problem. A cancel while the game is compiling mod scripts can also log `Fatal error compiling <mod> ... should be removed from the mod list`. The mod is fine and can stay: that line is the cancel stopping the compile, and the mod loads normally next time.
