using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Sandbox.Engine.Networking;
using Sandbox.Game.Entities;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Patches;

// How a cancel is carried out
// ---------------------------
// MyGuiScreenLoading runs the whole load inside one Update call (RunLoad), and
// catches any exception from it: it unloads, goes back to the main menu
// (UnloadOnException) and shows an error (OnLoadException). That is how the game
// handles a broken save.
//
// A cancel uses that same path. When the key has been held, the next safe point
// throws a MyLoadingException on the main thread. Safe points are places where
// the game itself can fail a load:
//
//   1. Start of MySession.Load / MySession.LoadMultiplayer  - nothing loaded yet
//   2. Start of MySession.LoadWorld                         - save, mods, scripts and definitions read, no entities
//   3. Right after MyEntities.Load                          - where the game reports broken entities
//   4. Right after the loading action returns               - everything loaded, before the game starts
//
// OnLoadException is then replaced, for a cancel only, by the game's own
// UnloadOnException(true) plus a short note that closes by itself. No error box.
// Unloading a single player world does not save it.

internal static class CancelPoint
{
    public static void Check()
    {
        if (LoadAbort.TryFire())
            throw new MyLoadingException(CancelNote.Text);
    }
}

// Arms the watcher for loading screens that load a world. The main menu's
// Inventory button also opens a loading screen (for MyGuiScreenLoadInventory);
// that one is left alone.
[HarmonyPatch]
internal static class LoadingScreenConstructorPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredConstructors(typeof(MyGuiScreenLoading)).Where(c => !c.IsStatic);

    private static void Postfix(object[] __args)
    {
        var screenToLoad = __args.Length > 0 ? __args[0] : null;
        if (screenToLoad is MyGuiScreenGamePlay)
            LoadAbort.Begin();
        else
            LoadAbort.End();
    }
}

[HarmonyPatch(typeof(MyGuiScreenLoading), "OnClosed")]
internal static class LoadingScreenClosedPatch
{
    private static void Postfix()
    {
        if (LoadAbort.Armed && !LoadAbort.Fired)
            LastSessionGuard.Forget();

        LoadAbort.End();
    }
}

// Safe points 1 and 2.
[HarmonyPatch]
internal static class SessionLoadCancelPoints
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "Load", "LoadMultiplayer", "LoadWorld" })
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(MySession)).Where(m => m.Name == name))
                yield return method;
        }
    }

    private static void Prefix() => CancelPoint.Check();
}

// Safe point 3. MyEntities.Load reports broken entities by returning false, and
// MySession.LoadWorld then throws a MyLoadingException, so failing here matches
// what the game already does for a broken save.
[HarmonyPatch]
internal static class EntitiesLoadedCancelPoint
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MyEntities))
            .Where(m => m.Name == "Load" && m.IsStatic && m.ReturnType == typeof(bool));

    private static void Postfix() => CancelPoint.Check();
}

// Safe point 4. RunLoad calls the gameplay screen's RunLoadingAction inside its
// try block, so throwing here still lands in the game's failure handling.
[HarmonyPatch(typeof(MyGuiScreenBase), "RunLoadingAction")]
internal static class LoadingActionCancelPoint
{
    private static void Postfix(MyGuiScreenBase __instance)
    {
        if (__instance is MyGuiScreenGamePlay)
            CancelPoint.Check();
    }
}

// Turns the game's "loading failed" handling into a quiet cancel. Once our cancel
// has fired, any load failure counts as the cancel: an exception thrown inside the
// game's own code can come back wrapped or replaced.
[HarmonyPatch(typeof(MyGuiScreenLoading), "OnLoadException")]
internal static class CancelInsteadOfErrorPatch
{
    private static readonly MethodInfo UnloadOnException =
        AccessTools.Method(typeof(MyGuiScreenLoading), "UnloadOnException", [typeof(bool)]);

    private static bool Prefix(MyGuiScreenLoading __instance)
    {
        if (!LoadAbort.Fired)
            return true;

        if (UnloadOnException == null)
        {
            // Game changed: let it show its error box, which still returns to the menu.
            LastSessionGuard.Restore();
            return true;
        }

        UnloadOnException.Invoke(__instance, [true]);
        LastSessionGuard.Restore();
        CancelNote.Show();
        MyLog.Default.WriteLine($"{Plugin.Name}: world load cancelled, back on the main menu");
        return false;
    }
}

// The game writes the Continue target before and during loading; keep a copy.
[HarmonyPatch]
internal static class LastSessionBackupPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MyLocalCache))
            .Where(m => m.Name == nameof(MyLocalCache.SaveLastSessionInfo));

    private static void Prefix() => LastSessionGuard.BeforeWrite();
}

// "Hold Escape to cancel loading" at the top of the loading screen. DrawInternal
// paints the loading screen both from Draw and from the redraws the loading code
// makes itself; Draw is the fallback if a game update renames it.
[HarmonyPatch]
internal static class LoadingHintPatch
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyGuiScreenLoading), "DrawInternal")
        ?? AccessTools.Method(typeof(MyGuiScreenLoading), nameof(MyGuiScreenLoading.Draw));

    private static void Postfix()
    {
        if (!LoadAbort.Armed)
            return;

        if (!Config.Current.ShowHint && !LoadAbort.Requested && !LoadAbort.Fired)
            return;

        MyGuiManager.DrawString(
            "LoadingScreen",
            LoadAbort.HintText(),
            new Vector2(0.5f, 0.03f),
            0.8f,
            new Color(255, 255, 255, 200),
            MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP
        );
    }
}

internal static class CancelNote
{
    public const string Text = "Loading cancelled. The world was not saved.";

    // A message box with no buttons that closes itself: no extra click.
    public static void Show()
    {
        try
        {
            MyGuiSandbox.AddScreen(
                MyGuiSandbox.CreateMessageBox(
                    MyMessageBoxStyleEnum.Info,
                    MyMessageBoxButtonsType.NONE_TIMEOUT,
                    messageText: new StringBuilder(Text),
                    messageCaption: new StringBuilder("Cancel World Load"),
                    timeoutInMiliseconds: 2500
                )
            );
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: could not show the cancel note: {e.Message}");
        }
    }
}
