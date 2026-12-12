# Cancel World Load

A Space Engineers client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar). If you click the wrong world, you can back out.

## What it does

**1. Countdown before loading (single player)**
When you load a world (Load Game list, Continue, scenarios, campaigns), this dialog appears first:

> **Load world?**
> My Survival World
> Loading in 3... Press Cancel or Esc to go back.
> [Load now] [Cancel]

Cancel or Esc leaves you on the menu, and nothing has been loaded. Cancel has focus, so pressing Enter by accident doesn't load the world. Set the countdown to 0 if you want it to wait for a click.

**2. Cancel key on the loading screen (Esc by default)**
Press the key while the world is loading. The plugin stops the load at the next safe point and returns you to the main menu:

| When you press it | What happens |
|---|---|
| Before the save is read | Aborts right away |
| While mods and definitions load | Aborts before any entities are created |
| While entities load | The load finishes, then the world is unloaded at once |

The aborted world is **not saved**. The "last session" record is not changed either, so Continue still opens the world you played before.

## Settings

Plugins menu → Cancel World Load:

- Confirm before loading (on)
- Countdown in seconds, 0 to 10 (3)
- Cancel on the loading screen (on)
- Cancel key (Escape)

## How it works

- `Patches/ConfirmLoadPatch.cs`: a prefix on `MySessionLoader.LoadSingleplayerSessionInternal`. This runs after the save's version check and before mods download or any menu closes. The prefix shows `Gui/LoadCountdownScreen.cs`, and calls the original method again only if you choose to load.
- `LoadAbort.cs`: while the loading screen is up, the game turns its input off and runs `MySession.Load` on the main thread. So a timer thread reads raw key states through `MyVRage.Platform.Input2.GetAsyncKeyStates`. On Windows that means `GetAsyncKeyState`; with Linux compat it reads the SDL key buffer. Key presses are ignored while the game window isn't active.
- `Patches/LoadingScreenPatches.cs`: a cancel is carried out at the start of `MySession.Load` or of `MySession.LoadWorld`. It throws a `MyLoadingException`, which the loading screen handles the same way as a broken save: unload, then the main menu. If the load has already reached entities, the loading screen's next `Update` runs `MySessionLoader.UnloadAndExitToMenu()`. A prefix on `MyLocalCache.SaveLastSessionInfo` stops an aborted load from replacing the Continue target.
- Each patch class is applied on its own (see `Plugin.Init`). If a game update breaks one hook, the other features keep working, and the failure is written to the game log.

## Building

This project uses the [client plugin template](https://github.com/CometWorks/client-plugin-template). Set `Bin64` and `Pulsar` in `Directory.Build.props.user`, then build it. The build deploys the plugin to Pulsar's `Local` folder. The project needs `AllowUnsafeBlocks` (already set), which Pulsar's compiler allows.

Before you publish on PluginHub, fill in `RepoId`, `Author` and `Commit` in `CancelWorldLoad.xml`.

## Limitations

- The countdown only applies to single player loads. Joining a server is not delayed, because waiting could time out the connection. The cancel key works on the loading screen for multiplayer too.
- During the main part of the load the game draws nothing, so the "Cancelling..." text may not appear. The cancel still takes effect at the next safe point.
