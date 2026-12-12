using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Elements;
using ClientPlugin.Settings.Tools;
using VRage.Input;

namespace ClientPlugin;

public class Config : INotifyPropertyChanged
{
    #region Options

    private bool cancelDuringLoading = true;
    private Binding cancelKey = new Binding(MyKeys.Escape);
    private float holdSeconds = 0.5f;
    private bool showHint = true;

    #endregion

    #region User interface

    public readonly string Title = "Cancel World Load";

    [Separator("Loading screen")]
    [Checkbox(
        label: "Cancel with a key",
        description: "Press the cancel key on the loading screen to stop loading and go back to the main menu. The world is not saved."
    )]
    public bool CancelDuringLoading
    {
        get => cancelDuringLoading;
        set => SetField(ref cancelDuringLoading, value);
    }

    [Keybind(
        label: "Cancel key",
        description: "Key that cancels loading. Ctrl, Alt and Shift must match the binding. Right click to unbind.",
        enabledBy: nameof(CancelDuringLoading)
    )]
    public Binding CancelKey
    {
        get => cancelKey;
        set => SetField(ref cancelKey, value);
    }

    [Slider(
        0f,
        3f,
        0.25f,
        SliderAttribute.SliderType.Float,
        label: "Hold time",
        description: "How long to hold the key before loading is cancelled, so a reflexive tap does not cancel. 0 cancels on a tap.",
        enabledBy: nameof(CancelDuringLoading),
        unit: "s"
    )]
    public float HoldSeconds
    {
        get => holdSeconds;
        set => SetField(ref holdSeconds, value);
    }

    [Checkbox(
        label: "Show hint",
        description: "Show \"Hold Escape to cancel loading\" at the bottom of the loading screen",
        enabledBy: nameof(CancelDuringLoading)
    )]
    public bool ShowHint
    {
        get => showHint;
        set => SetField(ref showHint, value);
    }

    #endregion

    #region Property change notification boilerplate

    public static readonly Config Default = new Config();
    public static readonly Config Current = ConfigStorage.Load();

    public event PropertyChangedEventHandler PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion
}
