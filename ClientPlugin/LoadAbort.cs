using System;
using System.Diagnostics;
using System.Threading;
using ClientPlugin.Settings.Tools;
using Sandbox.Game.Gui;
using VRage;
using VRage.Input;
using VRage.Utils;

namespace ClientPlugin;

// Watches the cancel key while a world loads, and remembers when the player has
// asked to cancel.
//
// While the loading screen is up the game turns its input off and runs the load
// on the main thread, so no game update reads the keyboard. A timer thread reads
// the raw key states through the platform layer instead (Windows:
// GetAsyncKeyState, Linux compat: the SDL key buffer). It measures how long the
// key is held, so a quick tap or a hold that ends during a long step still counts.
// The cancel itself is carried out on the main thread, at the next safe point
// (see Patches/LoadingScreenPatches.cs).
internal static class LoadAbort
{
    private const int PollIntervalMs = 30;

    private static readonly object Sync = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static Timer timer;
    private static Binding binding;
    private static double holdSeconds;
    private static double holdStartedAt = -1;

    // A world loading screen is open and the cancel key is being watched.
    public static volatile bool Armed;

    // The key was held long enough. Cleared when the cancel is carried out.
    public static volatile bool Requested;

    // The cancel was carried out: an exception was thrown into the load to stop it.
    // From then on, any load failure counts as this cancel, even if the game
    // wrapped or replaced the exception.
    public static volatile bool Fired;

    // The key is down but has not been held long enough yet.
    public static volatile bool Holding;

    // How far the hold is, 0 to 1.
    public static volatile float HoldProgress;

    // MyGuiScreenLoading.RunLoad is on the stack. Only then does an exception from
    // the load reach the game's failure handling; the game also reports progress
    // right after RunLoad returns, outside its try/catch.
    public static volatile bool InRunLoad;
    public static volatile int RunLoadThreadId;

    // RunLoad has returned: the screen now waits for the game, multiplayer
    // streaming and voxels to get ready.
    public static volatile bool RunLoadEnded;

    // The cancel was carried out (back on the main menu).
    public static volatile bool Handled;

    // Depth of game code that catches exceptions itself (MyEntities.Load,
    // MySession.Save). A cancel thrown in there would be swallowed, so none is thrown.
    [ThreadStatic] private static int catchingDepth;

    public static void EnterCatchingCode() => catchingDepth++;
    public static void ExitCatchingCode() => catchingDepth = Math.Max(0, catchingDepth - 1);

    // The loading screen the watcher is armed for. Its two-argument constructor
    // chains to the four-argument one, so the constructor postfix runs twice.
    private static object armedFor;

    private static int polling;

    public static void Begin(object loadingScreen)
    {
        if (loadingScreen != null && ReferenceEquals(loadingScreen, armedFor))
            return;

        armedFor = loadingScreen;
        var config = Config.Current;
        Requested = false;
        Fired = false;
        Handled = false;
        Holding = false;
        HoldProgress = 0f;
        InRunLoad = false;
        RunLoadEnded = false;
        holdStartedAt = -1;

        if (!config.CancelDuringLoading || config.CancelKey.Key == MyKeys.None)
        {
            Armed = false;
            return;
        }

        lock (Sync)
        {
            binding = config.CancelKey;
            holdSeconds = Math.Max(0f, config.HoldSeconds);
            Armed = true;
            timer ??= new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(0, PollIntervalMs);
        }
    }

    public static void End()
    {
        armedFor = null;
        Armed = false;
        Requested = false;
        Fired = false;
        Handled = false;
        Holding = false;
        HoldProgress = 0f;
        InRunLoad = false;
        RunLoadEnded = false;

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

    // Claims a pending cancel during the load, so it is carried out once only.
    // Returns true if the caller should throw now: only on the thread running
    // RunLoad, while RunLoad is on the stack. Elsewhere (a parallel task, or after
    // RunLoad) the cancel stays pending for the next safe point.
    public static bool TryFire()
    {
        if (!Armed || !Requested || Fired)
            return false;

        if (!InRunLoad || Environment.CurrentManagedThreadId != RunLoadThreadId)
            return false;

        if (catchingDepth > 0)
            return false;

        return Claim();
    }

    // Claims a pending cancel after the load (waiting phase). Also true if a cancel
    // was thrown into the load but game code swallowed it and the load went on.
    public static bool TryFireAfterLoad()
    {
        if (!Armed || InRunLoad || !RunLoadEnded || Handled)
            return false;

        if (Fired)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: the cancel was swallowed during the load, leaving the world now");
            return true;
        }

        return Requested && Claim();
    }

    private static bool Claim()
    {
        Requested = false;
        Fired = true;
        swallowKey = (int)binding.Key;
        swallowSince = Stopwatch.GetTimestamp();
        MyLog.Default.WriteLine($"{Plugin.Name}: cancelling the world load");
        return true;
    }

    public static string HintText()
    {
        var key = binding.ToString();

        if (Fired || Requested)
            return "Cancelling, returning to the main menu...";

        if (holdSeconds <= 0)
            return $"Press {key} to cancel loading";

        if (Holding)
            return $"Cancelling... {(int)(HoldProgress * 100f)}%";

        return $"Hold {key} to cancel loading";
    }

    private static void Poll(object _)
    {
        // Skip a tick rather than overlap with a slow one.
        if (Interlocked.Exchange(ref polling, 1) == 1)
            return;

        try
        {
            if (!Armed || Requested || Fired)
                return;

            // The loading screen went away without telling us: stop watching.
            if (MyGuiScreenLoading.Static == null)
            {
                End();
                return;
            }

            var down = IsGameWindowActive() && IsBindingDown(binding);
            var now = Clock.Elapsed.TotalSeconds;

            if (!down)
            {
                holdStartedAt = -1;
                Holding = false;
                HoldProgress = 0f;
                return;
            }

            if (holdStartedAt < 0)
                holdStartedAt = now;

            var progress = holdSeconds <= 0 ? 1.0 : Math.Min(1.0, (now - holdStartedAt) / holdSeconds);
            HoldProgress = (float)progress;

            if (progress >= 1.0)
            {
                Holding = false;
                Requested = true;
                MyLog.Default.WriteLine($"{Plugin.Name}: cancel key held, cancelling at the next safe point");
            }
            else
            {
                Holding = true;
            }
        }
        catch (Exception e)
        {
            // Never let the timer thread take the game down.
            MyLog.Default.WriteLine($"{Plugin.Name}: key watcher failed, disabling it: {e}");
            End();
        }
        finally
        {
            Interlocked.Exchange(ref polling, 0);
        }
    }

    // After a cancel the key is usually still held when the main menu opens. The
    // game would see it as a new press: Escape on the main menu asks "exit the game?".
    // So the game doesn't see presses of that key until it has been released.
    private static volatile int swallowKey;
    private static long swallowSince;
    private const double SwallowMaxSeconds = 30;

    public static bool ShouldSwallow(MyKeys key)
    {
        var held = swallowKey;
        if (held == 0 || (int)key != held)
            return false;

        var seconds = (Stopwatch.GetTimestamp() - swallowSince) / (double)Stopwatch.Frequency;
        if (seconds < SwallowMaxSeconds && IsKeyDown(held))
            return true;

        swallowKey = 0;
        return false;
    }

    private static unsafe bool IsKeyDown(int vk)
    {
        var input = MyVRage.Platform?.Input2;
        if (input == null)
            return false;

        byte* states = stackalloc byte[32];
        for (var i = 0; i < 32; i++)
            states[i] = 0;

        input.GetAsyncKeyStates(states);
        return (states[vk >> 3] & (1 << (vk & 7))) != 0;
    }

    // Same rule as Binding.IsPressed: the key is down and Ctrl, Alt and Shift match.
    private static unsafe bool IsBindingDown(Binding b)
    {
        var input = MyVRage.Platform?.Input2;
        if (input == null)
            return false;

        // One bit per key, 256 keys (same layout as MyKeyboardBuffer).
        byte* states = stackalloc byte[32];
        for (var i = 0; i < 32; i++)
            states[i] = 0;

        input.GetAsyncKeyStates(states);

        bool Down(int vk) => (states[vk >> 3] & (1 << (vk & 7))) != 0;

        // Windows virtual key codes; MyKeys uses the same values.
        // Generic and left/right codes are both checked, platforms report either.
        var shift = Down(0x10) || Down(0xA0) || Down(0xA1);
        var ctrl = Down(0x11) || Down(0xA2) || Down(0xA3);
        var alt = Down(0x12) || Down(0xA4) || Down(0xA5);

        // A modifier bound as the key itself is not also a modifier of the binding.
        var key = (int)b.Key;
        return Down(key)
            && (ctrl == b.Ctrl || key is 0x11 or 0xA2 or 0xA3)
            && (alt == b.Alt || key is 0x12 or 0xA4 or 0xA5)
            && (shift == b.Shift || key is 0x10 or 0xA0 or 0xA1);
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
}
