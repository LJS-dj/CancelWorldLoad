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

    private bool confirmBeforeLoading = true;
    private int countdownSeconds = 3;
    private bool cancelDuringLoading = true;
    private Binding cancelKey = new Binding(MyKeys.Escape);

    #endregion

    #region User interface

    public readonly string Title = "Cancel World Load";

    [Separator("Before loading")]
    [Checkbox(
        label: "Confirm before loading",
        description: "Show a short countdown with Load now and Cancel before a single player world starts loading"
    )]
    public bool ConfirmBeforeLoading
    {
        get => confirmBeforeLoading;
        set => SetField(ref confirmBeforeLoading, value);
    }

    [Slider(
        0f,
        10f,
        1f,
        SliderAttribute.SliderType.Integer,
        label: "Countdown",
        description: "Seconds before the world loads by itself. 0 waits until you click Load now.",
        enabledBy: nameof(ConfirmBeforeLoading),
        unit: "s"
    )]
    public int CountdownSeconds
    {
        get => countdownSeconds;
        set => SetField(ref countdownSeconds, value);
    }

    [Separator("While loading")]
    [Checkbox(
        label: "Cancel on the loading screen",
        description: "Press the cancel key on the loading screen to abort and return to the main menu. The world is not saved."
    )]
    public bool CancelDuringLoading
    {
        get => cancelDuringLoading;
        set => SetField(ref cancelDuringLoading, value);
    }

    [Keybind(
        label: "Cancel key",
        description: "Key that cancels loading. Modifiers are ignored. Right click to unbind.",
        enabledBy: nameof(CancelDuringLoading)
    )]
    public Binding CancelKey
    {
        get => cancelKey;
        set => SetField(ref cancelKey, value);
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
