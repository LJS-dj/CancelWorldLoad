using System;
using System.IO;
using HarmonyLib;
using Sandbox;
using Sandbox.Engine.Networking;
using VRage.Utils;

namespace ClientPlugin;

// Keeps "Continue" pointing at the world played before a cancelled load.
//
// The game records what Continue loads in LastSession.sbl (optionally mirrored to
// Steam Cloud). Depending on the game version and the kind of load it writes it when
// you click Load or Join, before the loading screen opens, or near the end of the load.
// So instead of guessing which write belongs to which load, this class keeps a copy of
// the record as it was after the last load that went through (or as found before the
// first write/load it sees), and a cancel puts that copy back.
// The in-memory override some game versions check first is restored the same way.
internal static class LastSessionGuard
{
    private static readonly object Sync = new();
    private static bool haveBaseline;
    private static byte[] baseline; // null: there was no file
    private static object overrideBaseline;

    // Called right before the game writes the file.
    public static void BeforeWrite()
    {
        if (!Config.Current.CancelDuringLoading)
            return;

        lock (Sync)
        {
            if (!haveBaseline)
                Capture("before the first write");
        }
    }

    // A world loading screen opened.
    public static void LoadStarting()
    {
        lock (Sync)
        {
            if (!haveBaseline)
                Capture("at the first world load");
        }
    }

    // The load went through (or failed on its own): what the game recorded now is the
    // Continue target to keep.
    public static void LoadFinished()
    {
        lock (Sync)
            Capture("after a load");
    }

    private static void Capture(string when)
    {
        try
        {
            var path = MyLocalCache.LastSessionPath;
            baseline = File.Exists(path) ? File.ReadAllBytes(path) : null;
            overrideBaseline = OverrideField()?.GetValue(null);
            haveBaseline = true;
            MyLog.Default.WriteLine($"{Plugin.Name}: remembered the Continue target {when} ({(baseline == null ? "none" : baseline.Length + " bytes")})");
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not back up the last session file: {e.Message}");
        }
    }

    // The load was cancelled: put the remembered record back.
    public static void Restore(bool onlyLogChanges = false)
    {
        byte[] snapshot;
        object overrideValue;
        lock (Sync)
        {
            if (!haveBaseline)
            {
                if (!onlyLogChanges)
                    MyLog.Default.WriteLine($"{Plugin.Name}: no Continue target remembered, left as is");
                return;
            }

            snapshot = baseline;
            overrideValue = overrideBaseline;
        }

        try
        {
            var path = MyLocalCache.LastSessionPath;
            var current = File.Exists(path) ? File.ReadAllBytes(path) : null;
            var changed = !SameBytes(current, snapshot);

            if (changed)
            {
                if (snapshot == null)
                    File.Delete(path);
                else
                    File.WriteAllBytes(path, snapshot);

                RestoreCloudCopy(snapshot);
            }

            var field = OverrideField();
            if (field != null && !ReferenceEquals(field.GetValue(null), overrideValue))
            {
                field.SetValue(null, overrideValue);
                changed = true;
            }

            if (changed)
                MyLog.Default.WriteLine($"{Plugin.Name}: restored the Continue target");
            else if (!onlyLogChanges)
                MyLog.Default.WriteLine($"{Plugin.Name}: the Continue target was not changed by the cancelled load");
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not restore the last session file: {e.Message}");
        }
    }

    private static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null)
            return a == b;
        if (a.Length != b.Length)
            return false;
        for (var i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }

    private static System.Reflection.FieldInfo OverrideField() =>
        AccessTools.Field(typeof(MyLocalCache), "LastSessionOverride");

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
