using System;
using System.Threading;
using Sandbox;
using Sandbox.Game.Gui;
using VRage;
using VRage.Input;
using VRage.Utils;

namespace ClientPlugin;

// Tracks one loading screen: watches the cancel key and remembers whether
// the player asked to abort.
//
// While the loading screen is up, the game turns its own input off and runs the
// whole world load on the main thread, so no game update reads the keyboard.
// Here a timer thread asks the platform layer for the raw key states instead
// (Windows: GetAsyncKeyState, Linux compat: the SDL key buffer).
internal static class LoadAbort
{
    private const int PollIntervalMs = 30;

    private static readonly object Sync = new();
    private static Timer timer;
    private static MyKeys watchedKey;

    // A loading screen is open and this plugin watches it.
    public static volatile bool Armed;

    // The player pressed the cancel key; cleared once the abort is carried out.
    public static volatile bool Requested;

    // The loading action (MySession.Load) has returned, so a world is in memory.
    public static volatile bool LoadActionReturned;

    public static void Begin()
    {
        var config = Config.Current;
        Requested = false;
        LoadActionReturned = false;

        if (!config.CancelDuringLoading || config.CancelKey.Key == MyKeys.None)
        {
            Armed = false;
            return;
        }

        lock (Sync)
        {
            watchedKey = config.CancelKey.Key;
            Armed = true;
            timer ??= new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(PollIntervalMs, PollIntervalMs);
        }
    }

    public static void End()
    {
        Armed = false;
        Requested = false;
        LoadActionReturned = false;

        lock (Sync)
        {
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public static void Dispose()
    {
        lock (Sync)
        {
            timer?.Dispose();
            timer = null;
        }
    }

    // Claims a pending abort request, so that it is carried out once only.
    public static bool TryConsume()
    {
        if (!Armed || !Requested)
            return false;

        Requested = false;
        Armed = false;
        return true;
    }

    private static void Poll(object _)
    {
        try
        {
            if (!Armed || Requested)
                return;

            // The loading screen went away without telling us: stop watching.
            if (MyGuiScreenLoading.Static == null)
            {
                End();
                return;
            }

            if (!IsGameWindowActive())
                return;

            if (IsKeyDown(watchedKey))
            {
                Requested = true;
                MyLog.Default.WriteLine($"{Plugin.Name}: cancel key pressed, aborting the world load");
            }
        }
        catch (Exception e)
        {
            // Never let the timer thread take the game down.
            MyLog.Default.WriteLine($"{Plugin.Name}: key watcher failed, disabling it: {e}");
            End();
        }
    }

    private static unsafe bool IsKeyDown(MyKeys key)
    {
        var input = MyVRage.Platform?.Input2;
        if (input == null)
            return false;

        // One bit per key, 256 keys (same layout as MyKeyboardBuffer).
        byte* states = stackalloc byte[32];
        for (var i = 0; i < 32; i++)
            states[i] = 0;

        input.GetAsyncKeyStates(states);

        var index = (int)key;
        return (states[index >> 3] & (1 << (index & 7))) != 0;
    }

    private static bool IsGameWindowActive()
    {
        try
        {
            var window = MyVRage.Platform?.Windows?.Window;
            return window == null || window.IsActive;
        }
        catch
        {
            return true;
        }
    }

    // Puts the game back on the main menu after a load has been aborted
    // (from the loading screen, once the world is in memory).
    public static void ExitToMainMenu(MyGuiScreenLoading loadingScreen)
    {
        MyLog.Default.WriteLine($"{Plugin.Name}: unloading the aborted world and returning to the main menu");

        // Mirrors MyGuiScreenLoading.UnloadOnException, which the game uses when a load fails.
        loadingScreen.CloseScreenNow();
        MySandboxGame.IsUpdateReady = true;
        MySandboxGame.AreClipmapsReady = true;
        MySandboxGame.RenderTasksFinished = true;
        Sandbox.Game.World.MySessionLoader.UnloadAndExitToMenu();
    }
}
