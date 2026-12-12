using System;
using System.Diagnostics;
using System.Text;
using Sandbox;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Gui;

// "Loading <world> in 3... [Load now] [Cancel]"
// Escape or the close button cancel. With 0 seconds it waits for a click.
internal class LoadCountdownScreen : MyGuiScreenBase
{
    private readonly string worldName;
    private readonly int seconds;
    private readonly Action onLoad;
    private readonly Action onCancel;
    private readonly Stopwatch timer = Stopwatch.StartNew();

    private MyGuiControlLabel statusLabel;
    private bool decided;

    public LoadCountdownScreen(string worldName, int seconds, Action onLoad, Action onCancel)
        : base(
            new Vector2(0.5f, 0.5f),
            MyGuiConstants.SCREEN_BACKGROUND_COLOR,
            new Vector2(0.42f, 0.27f),
            false,
            null,
            MySandboxGame.Config.UIBkOpacity,
            MySandboxGame.Config.UIOpacity
        )
    {
        this.worldName = worldName;
        this.seconds = Math.Max(0, seconds);
        this.onLoad = onLoad;
        this.onCancel = onCancel;

        EnabledBackgroundFade = true;
        m_closeOnEsc = true;
        m_drawEvenWithoutFocus = true;
        CanHideOthers = true;
        CanBeHidden = true;
        CloseButtonEnabled = true;

        RecreateControls(true);
    }

    public override string GetFriendlyName() => nameof(LoadCountdownScreen);

    public override void RecreateControls(bool constructor)
    {
        base.RecreateControls(constructor);
        AddCaption("Load world?");

        var nameLabel = new MyGuiControlLabel(
            position: new Vector2(0f, -0.045f),
            text: Shorten(worldName, 48),
            originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER
        );
        Controls.Add(nameLabel);

        statusLabel = new MyGuiControlLabel(
            position: new Vector2(0f, -0.005f),
            text: StatusText(),
            originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER
        );
        Controls.Add(statusLabel);

        var loadButton = new MyGuiControlButton(text: new StringBuilder("Load now"));
        loadButton.Position = new Vector2(-0.08f, 0.07f);
        loadButton.ButtonClicked += _ => Decide(load: true);
        Controls.Add(loadButton);

        var cancelButton = new MyGuiControlButton(text: new StringBuilder("Cancel"));
        cancelButton.Position = new Vector2(0.08f, 0.07f);
        cancelButton.ButtonClicked += _ => Decide(load: false);
        Controls.Add(cancelButton);

        // Cancel has focus, so a stray Enter does not load the wrong world.
        FocusedControl = cancelButton;
    }

    public override bool Update(bool hasFocus)
    {
        if (!decided && seconds > 0)
        {
            if (timer.Elapsed.TotalSeconds >= seconds)
                Decide(load: true);
            else if (statusLabel != null)
                statusLabel.Text = StatusText();
        }

        return base.Update(hasFocus);
    }

    // Escape, the X button, or anything else that closes us without a choice is a cancel.
    protected override void OnClosed()
    {
        base.OnClosed();

        if (decided)
            return;

        decided = true;
        onCancel?.Invoke();
    }

    private void Decide(bool load)
    {
        if (decided)
            return;

        decided = true;
        CloseScreen();

        if (load)
            onLoad?.Invoke();
        else
            onCancel?.Invoke();
    }

    private string StatusText()
    {
        if (seconds <= 0)
            return "Press Load now to continue, or Cancel to go back.";

        var left = Math.Max(1, (int)Math.Ceiling(seconds - timer.Elapsed.TotalSeconds));
        return $"Loading in {left}... Press Cancel or Esc to go back.";
    }

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : text.Substring(0, max - 3) + "...";
}
