using System;
using System.Reflection;
using ClientPlugin.Patches;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Layouts;
using HarmonyLib;
using Sandbox.Graphics.GUI;
using VRage.Plugins;
using VRage.Utils;

// Define assembly version when compiled by Pulsar
#if !LOCAL_BUILD
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

#endif
namespace ClientPlugin;

// ReSharper disable once UnusedType.Global
public class Plugin : IPlugin
{
    public const string Name = "CancelWorldLoad";
    public static Plugin Instance { get; private set; }
    private SettingsGenerator settingsGenerator;

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    public void Init(object gameInstance)
    {
        Instance = this;
        Instance.settingsGenerator = new SettingsGenerator();

        ApplyPatches(new Harmony(Name));
    }

    // Patches one feature at a time, so a game update that breaks one hook only turns
    // that feature off (written to the game log).
    private static bool HasPatch(Harmony harmony, string methodName)
    {
        foreach (var method in harmony.GetPatchedMethods())
            if (method.Name == methodName)
                return true;
        return false;
    }

    private static void ApplyPatches(Harmony harmony)
    {
        bool Patch(Type type)
        {
            try
            {
                harmony.CreateClassProcessor(type).Patch();
                return true;
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Name}: patch {type.Name} failed, that feature is disabled: {e}");
                return false;
            }
        }

        // The Continue target is kept even if cancelling itself cannot work.
        Patch(typeof(LastSessionBackupPatch));

        var core = Patch(typeof(LoadingScreenConstructorPatch))
            & Patch(typeof(LoadingScreenClosedPatch))
            & Patch(typeof(RunLoadTrackingPatch));

        if (!core || !CancelActions.Init())
        {
            MyLog.Default.WriteLine($"{Name}: the loading screen changed in this game version, cancelling is off");
            return;
        }

        if (!Patch(typeof(SwallowHeldCancelKeyPatch)) || !HasPatch(harmony, "IsNewKeyPressed"))
            MyLog.Default.WriteLine($"{Name}: could not hook key presses; a held Escape may open the exit prompt after a cancel");
        CancelNote.HoldCountdown = Patch(typeof(CancelNoteCountdownPatch)) && CancelNoteCountdownPatch.Ready;
        Patch(typeof(LoadingHintPatch));
        Patch(typeof(WaitingPhaseCancelPatch));

        // Only throw into the load if the handler that turns it into a quiet cancel is in
        // place; otherwise the player would see the game's error box.
        if (Patch(typeof(CancelInsteadOfErrorPatch)))
        {
            Patch(typeof(SessionLoadCancelPoints));
            Patch(typeof(EntitiesLoadedCancelPoint));
            Patch(typeof(ProgressCancelPoint));
            Patch(typeof(LoadingActionCancelPoint));
        }
    }

    public void Dispose()
    {
        // IMPORTANT: Do NOT call harmony.UnpatchAll() here! It may break other plugins.
        LoadAbort.Dispose();
        Instance = null;
    }

    public void Update()
    {
    }

    // ReSharper disable once UnusedMember.Global
    public void OpenConfigDialog()
    {
        Instance.settingsGenerator.SetLayout<Simple>();
        MyGuiSandbox.AddScreen(Instance.settingsGenerator.Dialog);
    }
}
