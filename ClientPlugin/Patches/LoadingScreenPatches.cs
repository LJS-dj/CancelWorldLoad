using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Engine.Networking;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Patches;

// Cancel key on the loading screen.
//
// MyGuiScreenLoading runs the whole load (MySession.Load) synchronously inside
// one Update call, so it cannot be stopped at an arbitrary point. A pending
// cancel is carried out at the first safe point:
//
//   1. At the start of MySession.Load, before anything of the world is loaded.
//   2. At the start of MySession.LoadWorld, after the save file and mods are read
//      but before entities are created.
//   For 1 and 2 a MyLoadingException is thrown. The loading screen catches it
//   and takes the same route it takes for a broken save: unload, back to the
//   main menu, show the message.
//
//   3. If the key was pressed later (while entities load), the loading screen's
//      next Update unloads the world and returns to the main menu.
//
// Unloading a single player world does not save it, so nothing is written to the save.

[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class LoadingScreenLifetimePatch
{
    [HarmonyPostfix]
    [HarmonyPatch("OnClosed")]
    private static void OnClosedPostfix()
    {
        LoadAbort.End();
    }

    [HarmonyPostfix]
    [HarmonyPatch("RunLoad")]
    private static void RunLoadPostfix()
    {
        LoadAbort.LoadActionReturned = true;
    }

    // Checkpoint 3: the world is in memory, but the player wants out.
    [HarmonyPrefix]
    [HarmonyPatch(nameof(MyGuiScreenLoading.Update))]
    private static bool UpdatePrefix(MyGuiScreenLoading __instance, ref bool __result)
    {
        if (!LoadAbort.LoadActionReturned || MySession.Static == null)
            return true;

        if (!LoadAbort.TryConsume())
            return true;

        try
        {
            LoadAbort.ExitToMainMenu(__instance);
            ShowCancelledMessage();
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: failed to leave the aborted world: {e}");
        }

        __result = false;
        return false;
    }

    // Tells the player, on the loading screen, that the cancel was seen.
    // Only visible once the game draws again (after the blocking part of the load).
    [HarmonyPostfix]
    [HarmonyPatch(nameof(MyGuiScreenLoading.Draw))]
    private static void DrawPostfix()
    {
        if (!LoadAbort.Armed || !LoadAbort.Requested)
            return;

        MyGuiManager.DrawString(
            "LoadingScreen",
            "Cancelling, returning to the main menu...",
            new Vector2(0.5f, 0.9f),
            1f,
            Color.White,
            MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_BOTTOM
        );
    }

    internal static void ShowCancelledMessage()
    {
        MyGuiSandbox.AddScreen(
            MyGuiSandbox.CreateMessageBox(
                MyMessageBoxStyleEnum.Info,
                MyMessageBoxButtonsType.OK,
                messageText: new System.Text.StringBuilder(CancelledText),
                messageCaption: new System.Text.StringBuilder("Cancel World Load")
            )
        );
    }

    internal const string CancelledText = "World loading was cancelled. The world was not saved.";
}

// Any loading screen constructor (the short one chains to the long one, which is harmless).
[HarmonyPatch]
internal static class LoadingScreenConstructorPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredConstructors(typeof(MyGuiScreenLoading)).Where(c => !c.IsStatic);

    private static void Postfix()
    {
        LoadAbort.Begin();
    }
}

// Checkpoints 1 and 2.
[HarmonyPatch]
internal static class SessionLoadCheckpointPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MySession), nameof(MySession.Load),
        [
            typeof(string), typeof(MyObjectBuilder_Checkpoint), typeof(ulong), typeof(bool), typeof(bool),
        ]);

        var loadWorld = AccessTools.Method(typeof(MySession), "LoadWorld",
        [
            typeof(MyObjectBuilder_Checkpoint), typeof(MyObjectBuilder_Sector),
        ]);
        if (loadWorld != null)
            yield return loadWorld;
    }

    private static void Prefix()
    {
        if (LoadAbort.TryConsume())
            throw new MyLoadingException(LoadingScreenLifetimePatch.CancelledText);
    }
}

// The game records the world as the "last session" (what Continue loads) right
// after LoadWorld. Skip that for an aborted load, so Continue still opens the
// world played before the misclick.
[HarmonyPatch]
internal static class KeepLastSessionPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MyLocalCache))
            .Where(m => m.Name == nameof(MyLocalCache.SaveLastSessionInfo) && m.ReturnType == typeof(bool));

    private static bool Prefix(ref bool __result)
    {
        if (!LoadAbort.Armed || !LoadAbort.Requested)
            return true;

        __result = true;
        return false;
    }
}
