using System;
using System.IO;
using HarmonyLib;
using Sandbox;
using Sandbox.Engine.Networking;
using Sandbox.Game.World;
using VRage.Utils;

namespace ClientPlugin;

// Keeps "Continue" pointing at the world played before a cancelled load.
//
// The game writes LastSession.sbl (what Continue loads, optionally mirrored to Steam
// Cloud) near the end of a single player load, and when you click Join on a server,
// before the loading screen opens. Before the first such write of a load attempt this
// class keeps a copy of the old file. A cancel puts it back; a load that goes through
// drops the copy. Writes while playing (saving the game) are not a load and are ignored.
internal static class LastSessionGuard
{
    private static readonly object Sync = new();
    private static bool pending;
    private static byte[] previous; // null: there was no file

    // Called right before the game writes the file.
    public static void BeforeWrite()
    {
        if (!Config.Current.CancelDuringLoading)
            return;

        // Saving while playing also records the last session; that is not a load.
        if (MySession.Static != null && !LoadAbort.InRunLoad)
            return;

        lock (Sync)
        {
            // Keep the value from before the first write of this attempt.
            if (pending)
                return;

            try
            {
                var path = MyLocalCache.LastSessionPath;
                previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
                pending = true;
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Plugin.Name}: could not back up the last session file: {e.Message}");
            }
        }
    }

    // The load went through (or failed on its own): keep what the game recorded.
    public static void Forget()
    {
        lock (Sync)
        {
            pending = false;
            previous = null;
        }
    }

    // The load was cancelled: put the old record back.
    public static void Restore()
    {
        byte[] snapshot;
        lock (Sync)
        {
            if (!pending)
                return;

            snapshot = previous;
            pending = false;
            previous = null;
        }

        try
        {
            var path = MyLocalCache.LastSessionPath;
            if (snapshot == null)
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            else
            {
                File.WriteAllBytes(path, snapshot);
            }

            RestoreCloudCopy(snapshot);
            MyLog.Default.WriteLine($"{Plugin.Name}: restored the last session record (Continue target)");
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not restore the last session file: {e.Message}");
        }
    }

    // The game mirrors the file to Steam Cloud when that option is on, and may load the
    // cloud copy at the next start. Looked up by name so the plugin still compiles and
    // runs on game versions where these members differ.
    private static void RestoreCloudCopy(byte[] snapshot)
    {
        try
        {
            if (!IsCloudOn())
                return;

            var cloudPath = (string)AccessTools.Property(typeof(MyLocalCache), "LastSessionCloudPath")?.GetValue(null);
            if (cloudPath == null)
                return;

            var gameService = AccessTools.TypeByName("Sandbox.Engine.Networking.MyGameService");
            if (gameService == null)
                return;

            if (snapshot != null)
                AccessTools.Method(gameService, "SaveToCloud", [typeof(string), typeof(byte[])])
                    ?.Invoke(null, [cloudPath, snapshot]);
            else
                AccessTools.Method(gameService, "DeleteFromCloud", [typeof(string)])
                    ?.Invoke(null, [cloudPath]);
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not restore the Steam Cloud copy of the last session: {e.Message}");
        }
    }

    private static bool IsCloudOn()
    {
        // Newer games: a player option. Older games: a platform constant.
        var config = MySandboxGame.Config;
        var option = config == null ? null : AccessTools.Property(config.GetType(), "UseCloudToSaveLastSession");
        if (option != null && option.GetValue(config) is bool on)
            return on;

        var platform = AccessTools.TypeByName("Sandbox.Engine.Utils.MyPlatformGameSettings")
            ?? AccessTools.TypeByName("VRage.MyPlatformGameSettings");
        var field = platform == null ? null : AccessTools.Field(platform, "GAME_LAST_SESSION_TO_CLOUD");
        return field?.GetValue(null) is bool constant && constant;
    }
}
