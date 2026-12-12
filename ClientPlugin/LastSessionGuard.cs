using System;
using System.Diagnostics;
using System.IO;
using Sandbox.Engine.Networking;
using VRage.Utils;

namespace ClientPlugin;

// Keeps "Continue" pointing at the world played before a cancelled load.
//
// The game writes LastSession.sbl (what Continue loads) at two moments: after a
// single player world has loaded its entities, and when you click Join on a
// server, before the loading screen even opens. Before each write this class
// keeps a copy of the old file. If the load is then cancelled, the old file is
// put back. A load that completes drops the copy.
internal static class LastSessionGuard
{
    // Ignore copies older than this: they cannot belong to the load being cancelled.
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);

    private static readonly object Sync = new();
    private static bool hasCopy;
    private static byte[] previous; // null: there was no file
    private static readonly Stopwatch Age = new();

    // Called right before the game writes the file.
    public static void BeforeWrite()
    {
        try
        {
            var path = MyLocalCache.LastSessionPath;
            lock (Sync)
            {
                previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
                hasCopy = true;
                Age.Restart();
            }
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not back up the last session file: {e.Message}");
            lock (Sync)
                hasCopy = false;
        }
    }

    // A world finished loading: its last session record stays.
    public static void Forget()
    {
        lock (Sync)
        {
            hasCopy = false;
            previous = null;
        }
    }

    // The load was cancelled: put the old record back.
    public static void Restore()
    {
        lock (Sync)
        {
            if (!hasCopy || Age.Elapsed > MaxAge)
            {
                hasCopy = false;
                return;
            }

            try
            {
                var path = MyLocalCache.LastSessionPath;
                if (previous == null)
                    File.Delete(path);
                else
                    File.WriteAllBytes(path, previous);

                MyLog.Default.WriteLine($"{Plugin.Name}: restored the last session record (Continue target)");
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Plugin.Name}: could not restore the last session file: {e.Message}");
            }
            finally
            {
                hasCopy = false;
                previous = null;
            }
        }
    }
}
