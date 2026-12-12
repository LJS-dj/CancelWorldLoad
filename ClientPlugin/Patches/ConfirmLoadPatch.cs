using System;
using System.Reflection;
using ClientPlugin.Gui;
using HarmonyLib;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;

namespace ClientPlugin.Patches;

// Shows a short countdown with "Load now" and "Cancel" before a single player
// world loads.
//
// MySessionLoader.LoadSingleplayerSessionInternal runs after the save's checkpoint
// is read and the version check is passed, but before mods download and before
// any menu is closed. Cancelling here leaves you on the menu you clicked from,
// with nothing loaded.
//
// Every single player load goes through it: Load Game list, Continue, scenarios
// and campaigns.
[HarmonyPatch(typeof(MySessionLoader), "LoadSingleplayerSessionInternal")]
internal static class ConfirmLoadPatch
{
    private static bool bypass;

    private static bool Prefix(MethodBase __originalMethod, object[] __args)
    {
        if (bypass || !Config.Current.ConfirmBeforeLoading)
            return true;

        try
        {
            var checkpoint = __args.Length > 0 ? __args[0] as MyObjectBuilder_Checkpoint : null;
            var worldName = checkpoint?.SessionName;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "this world";

            var args = (object[])__args.Clone();
            MyGuiSandbox.AddScreen(new LoadCountdownScreen(
                worldName,
                Config.Current.CountdownSeconds,
                onLoad: () => Continue(__originalMethod, args),
                onCancel: () => MyLog.Default.WriteLine($"{Plugin.Name}: world load cancelled before it started")
            ));
            return false;
        }
        catch (Exception e)
        {
            // If the dialog cannot be shown, load as the game would have.
            MyLog.Default.WriteLine($"{Plugin.Name}: could not show the countdown, loading directly: {e}");
            return true;
        }
    }

    private static void Continue(MethodBase method, object[] args)
    {
        bypass = true;
        try
        {
            method.Invoke(null, args);
        }
        catch (TargetInvocationException e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: loading the world failed: {e.InnerException}");
        }
        finally
        {
            bypass = false;
        }
    }
}
