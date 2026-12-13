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
// The loading screen works in two phases:
//
// 1. RunLoad: on its first Update the screen runs the whole load synchronously on
//    the main thread, inside a try/catch. Any exception takes the game's failure path
//    (OnLoadException -> UnloadOnException(true) -> main menu), the same as a broken
//    save. A cancel throws a MyLoadingException at the next safe point:
//      - the start of MySession.Load / LoadMultiplayer (nothing loaded yet)
//      - the start of MySession.LoadWorld (mods, scripts, definitions done; no entities)
//      - right after MyEntities.Load (where the game itself reports broken entities)
//      - each progress update (SetProgress), on game versions that have it, but not
//        inside MyEntities.Load or MySession.Save: those catch exceptions themselves,
//        which would swallow the cancel and skip their cleanup
//      - right after the loading action returns
//    It only throws on the thread running RunLoad, while RunLoad is on the stack: the
//    game also reports progress from parallel tasks, and once more after RunLoad
//    returns, outside its try/catch.
//    OnLoadException is then replaced, for a cancel, by UnloadOnException(true) and a
//    note that closes by itself. Once the cancel has been thrown, any load failure
//    counts as the cancel: game code can catch it and throw its own exception instead.
//
// 2. Waiting: after RunLoad the screen ticks every frame until the game, multiplayer
//    streaming and voxels are ready. A cancel here calls UnloadOnException(true) directly.
//    So does a cancel that was thrown into the load but swallowed by game code anyway.
//
// Unloading a single player world does not save it. Plugin.Init applies these
// classes one by one, and only applies the cancel points if the handler is in place.

internal static class CancelActions
{
    private static MethodInfo unloadOnException;
    private static FieldInfo exceptionDuringLoad;

    // Resolves the game's own teardown. False if a game update removed it.
    public static bool Init()
    {
        unloadOnException = AccessTools.Method(typeof(MyGuiScreenLoading), "UnloadOnException", [typeof(bool)]);
        exceptionDuringLoad = AccessTools.Field(typeof(MyGuiScreenLoading), "m_exceptionDuringLoad");
        return unloadOnException != null;
    }

    // Back to the main menu through the game's failed-load teardown, without the error box.
    public static void ExitToMenu(MyGuiScreenLoading screen, bool afterLoad)
    {
        // After RunLoad, mark the load as failed so the screen closes without starting the game.
        if (afterLoad)
            exceptionDuringLoad?.SetValue(screen, true);

        LoadAbort.Handled = true;
        unloadOnException.Invoke(screen, [true]);
        CancelNote.Show();
        MyLog.Default.WriteLine($"{Plugin.Name}: world load cancelled, back on the main menu");
    }
}

internal static class CancelPoint
{
    // The game writes this message to its log ("Error during loading session: ..."),
    // so the log says where the "error" came from.
    public const string ExceptionMessage =
        "Loading cancelled by the player with the Cancel World Load plugin. This is not a broken world.";

    public static void Check()
    {
        if (LoadAbort.TryFire())
            throw new MyLoadingException(ExceptionMessage);
    }
}

// Arms the watcher for loading screens that load a world. The main menu's Inventory
// button also opens a loading screen (for MyGuiScreenLoadInventory); that one is left alone.
[HarmonyPatch]
internal static class LoadingScreenConstructorPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredConstructors(typeof(MyGuiScreenLoading)).Where(c => !c.IsStatic);

    private static void Postfix(MyGuiScreenLoading __instance, object[] __args)
    {
        var screenToLoad = __args.Length > 0 ? __args[0] : null;
        if (screenToLoad is MyGuiScreenGamePlay)
            LoadAbort.Begin(__instance);
        else
            LoadAbort.End();
    }
}

[HarmonyPatch(typeof(MyGuiScreenLoading), "OnClosed")]
internal static class LoadingScreenClosedPatch
{
    private static void Postfix() => LoadAbort.End();
}

// Tracks when RunLoad is on the stack, and on which thread.
[HarmonyPatch(typeof(MyGuiScreenLoading), "RunLoad")]
internal static class RunLoadTrackingPatch
{
    private static void Prefix()
    {
        LoadAbort.RunLoadThreadId = Environment.CurrentManagedThreadId;
        LoadAbort.InRunLoad = true;
    }

    private static Exception Finalizer(Exception __exception)
    {
        LoadAbort.InRunLoad = false;
        LoadAbort.RunLoadEnded = true;
        return __exception;
    }
}

// Turns the game's "loading failed" handling into a quiet cancel.
[HarmonyPatch(typeof(MyGuiScreenLoading), "OnLoadException")]
internal static class CancelInsteadOfErrorPatch
{
    private static bool Prefix(MyGuiScreenLoading __instance)
    {
        if (!LoadAbort.Fired)
            return true;

        CancelActions.ExitToMenu(__instance, afterLoad: false);
        return false;
    }
}

// Safe points: start of the session load, and of LoadWorld.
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

// Safe point: right after the entities. MyEntities.Load reports broken entities by
// returning false, and LoadWorld then throws a MyLoadingException, so failing here
// matches what the game already does for a broken save.
[HarmonyPatch]
internal static class EntitiesLoadedCancelPoint
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MyEntities))
            .Where(m => m.Name == "Load" && m.IsStatic && m.ReturnType == typeof(bool));

    // MyEntities.Load reports progress on the main thread inside a try/catch that
    // returns false, and skips its cleanup then. No cancel is thrown inside it.
    private static void Prefix() => LoadAbort.EnterCatchingCode();

    // Right after it, the cancel is thrown (returning an exception throws it).
    private static Exception Finalizer(Exception __exception)
    {
        LoadAbort.ExitCatchingCode();
        if (__exception != null)
            return __exception;

        try
        {
            CancelPoint.Check();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }
}

// MySession.Save catches exceptions and returns false, and the loading screen's progress
// reaches it (a campaign start saves the new world during the load). No cancel is thrown
// inside a save; it happens at the next safe point instead.
[HarmonyPatch]
internal static class SaveIsNotACancelPoint
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MySession)).Where(m => m.Name == "Save");

    private static bool Prepare() => TargetMethods().Any();

    private static void Prefix() => LoadAbort.EnterCatchingCode();

    private static void Finalizer() => LoadAbort.ExitCatchingCode();
}

// Safe point: each progress update. Newer game versions report loading progress
// through MyGuiScreenLoading.SetProgress(float); older ones don't, and then this
// class is skipped. Not inside MyEntities.Load and MySession.Save, which catch
// exceptions themselves (see above).
[HarmonyPatch]
internal static class ProgressCancelPoint
{
    private static MethodBase Target() =>
        AccessTools.Method(typeof(MyGuiScreenLoading), "SetProgress", [typeof(float)]);

    private static bool Prepare() => Target() != null;

    private static MethodBase TargetMethod() => Target();

    private static void Postfix() => CancelPoint.Check();
}

// Safe point: right after the loading action, still inside RunLoad's try block.
[HarmonyPatch(typeof(MyGuiScreenBase), "RunLoadingAction")]
internal static class LoadingActionCancelPoint
{
    private static void Postfix(MyGuiScreenBase __instance)
    {
        if (__instance is MyGuiScreenGamePlay)
            CancelPoint.Check();
    }
}

// Phase 2: the world is loaded and the screen waits for the game to get ready.
// Also catches a cancel that was requested during the load but never reached a safe point.
[HarmonyPatch(typeof(MyGuiScreenLoading), nameof(MyGuiScreenLoading.Update))]
internal static class WaitingPhaseCancelPatch
{
    private static void Postfix(MyGuiScreenLoading __instance, bool __result)
    {
        if (!__result || __instance.State != MyGuiScreenState.OPENED || MySession.Static == null)
            return;

        if (!LoadAbort.TryFireAfterLoad())
            return;

        CancelActions.ExitToMenu(__instance, afterLoad: true);
    }
}

// "Hold Escape to cancel loading" at the bottom of the loading screen. DrawInternal paints
// the loading screen both from Draw and from the redraws during the load (DrawLoading);
// Draw is the fallback if a game update renames it.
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
            new Vector2(0.5f, 0.985f),
            0.8f,
            new Color(200, 200, 200, 220),
            MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_BOTTOM
        );
    }
}

// The cancel key is usually still held when the main menu opens; without this the
// menu sees Escape as a new press and asks whether to exit the game.
[HarmonyPatch]
internal static class SwallowHeldCancelKeyPatch
{
    private static MethodBase TargetMethod()
    {
        var type = AccessTools.TypeByName("VRage.Input.MyVRageInput") ?? VRage.Input.MyInput.Static?.GetType();
        return type == null ? null : AccessTools.Method(type, "IsNewKeyPressed", new[] { typeof(VRage.Input.MyKeys) });
    }

    private static bool Prepare() => TargetMethod() != null;

    // __0: the key, by position, as the parameter name differs between builds.
    private static bool Prefix(VRage.Input.MyKeys __0, ref bool __result)
    {
        if (!LoadAbort.ShouldSwallow(__0))
            return true;

        __result = false;
        return false;
    }
}

internal static class CancelNote
{
    public const string Text = "Loading cancelled. The world was not saved.";

    private const int SmoothFramesNeeded = 5;
    private const int HitchMilliseconds = 100;

    // The box is shown while the game is still unloading the world and loading the
    // main menu background, which can block the main thread for seconds. Its timeout
    // counts from when it was created, so it would close almost at once. The
    // countdown is held until the box has had focus for a run of smooth frames.
    internal static bool HoldCountdown;
    internal static MyGuiScreenMessageBox Box;
    private static int smoothFrames;
    private static int lastFrameMs;

    // A message box with no buttons that closes itself: no extra click.
    public static void Show()
    {
        try
        {
            Box = MyGuiSandbox.CreateMessageBox(
                MyMessageBoxStyleEnum.Info,
                MyMessageBoxButtonsType.NONE_TIMEOUT,
                messageText: new StringBuilder(Text),
                messageCaption: new StringBuilder("Cancel World Load"),
                // Without the countdown hold, a long timeout so it is still seen.
                timeoutInMiliseconds: HoldCountdown ? 1200 : 6000
            );
            smoothFrames = 0;
            lastFrameMs = MyGuiManager.TotalTimeInMilliseconds;
            MyGuiSandbox.AddScreen(Box);
        }
        catch (Exception e)
        {
            Box = null;
            MyLog.Default.WriteLine($"{Plugin.Name}: could not show the cancel note: {e.Message}");
        }
    }

    // True while the countdown should not run yet.
    internal static bool ShouldHold(bool hasFocus)
    {
        var now = MyGuiManager.TotalTimeInMilliseconds;
        var delta = now - lastFrameMs;
        lastFrameMs = now;

        if (!hasFocus || delta > HitchMilliseconds)
            smoothFrames = 0;
        else if (smoothFrames < SmoothFramesNeeded)
            smoothFrames++;

        return smoothFrames < SmoothFramesNeeded;
    }
}

[HarmonyPatch(typeof(MyGuiScreenMessageBox), nameof(MyGuiScreenMessageBox.Update))]
internal static class CancelNoteCountdownPatch
{
    private static AccessTools.FieldRef<MyGuiScreenMessageBox, int> timeoutStart;

    // Harmony skips the class without an error when Prepare returns false.
    internal static bool Ready => timeoutStart != null;

    private static bool Prepare()
    {
        var field = AccessTools.Field(typeof(MyGuiScreenMessageBox), "m_timeoutStartedTimeInMiliseconds");
        if (field == null || field.FieldType != typeof(int))
            return false;

        timeoutStart = AccessTools.FieldRefAccess<MyGuiScreenMessageBox, int>(field);
        return true;
    }

    private static void Prefix(MyGuiScreenMessageBox __instance, bool hasFocus)
    {
        if (!ReferenceEquals(__instance, CancelNote.Box))
            return;

        if (CancelNote.ShouldHold(hasFocus))
            timeoutStart(__instance) = MyGuiManager.TotalTimeInMilliseconds;
        else
            CancelNote.Box = null; // countdown runs from here
    }
}
