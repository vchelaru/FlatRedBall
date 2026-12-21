using EngineUnitTests.TestSupport;
using FlatRedBall.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Shouldly;
using Xunit;
using Keyboard = FlatRedBall.Input.Keyboard;
using Mouse = FlatRedBall.Input.Mouse;

namespace EngineUnitTests.Input;

// Injected input replaces hardware state for a device and flows through the device's normal per-frame update,
// so pushed/down/released behave as for a real player. With nothing injected, the hardware state passed to the
// update seam is what the device reports, as before.
[Collection(nameof(EngineStatefulTestCollection))]
public class InputInjectionTests
{
    public InputInjectionTests()
    {
        // Mouse.Update converts to world coordinates through SpriteManager.Camera.
        EngineTestBootstrap.EnsureInitialized();
    }

    #region Keyboard

    [Fact]
    public void Keyboard_NoInjection_ReportsHardwareState()
    {
        var keyboard = new Keyboard();

        keyboard.Update(new KeyboardState(Keys.A));
        keyboard.KeyPushed(Keys.A).ShouldBeTrue();
        keyboard.KeyDown(Keys.A).ShouldBeTrue();

        keyboard.Update(new KeyboardState());
        keyboard.KeyReleased(Keys.A).ShouldBeTrue();
        keyboard.KeyDown(Keys.A).ShouldBeFalse();
    }

    [Fact]
    public void Keyboard_InjectKey_IsPushedThenDownThenReleased()
    {
        var keyboard = new Keyboard();

        keyboard.InjectKey(Keys.Space, true);
        keyboard.Update(new KeyboardState());
        keyboard.KeyPushed(Keys.Space).ShouldBeTrue();
        keyboard.KeyDown(Keys.Space).ShouldBeTrue();

        keyboard.Update(new KeyboardState());
        keyboard.KeyPushed(Keys.Space).ShouldBeFalse();
        keyboard.KeyDown(Keys.Space).ShouldBeTrue();

        keyboard.InjectKey(Keys.Space, false);
        keyboard.Update(new KeyboardState());
        keyboard.KeyReleased(Keys.Space).ShouldBeTrue();
        keyboard.KeyDown(Keys.Space).ShouldBeFalse();
    }

    [Fact]
    public void Keyboard_InjectKey_IgnoresHardwareKeys()
    {
        var keyboard = new Keyboard();

        keyboard.InjectKey(Keys.Space, true);
        keyboard.Update(new KeyboardState(Keys.A));

        keyboard.KeyDown(Keys.A).ShouldBeFalse();
        keyboard.KeyDown(Keys.Space).ShouldBeTrue();
    }

    [Fact]
    public void Keyboard_UseInjectedInputOnly_IgnoresHardwareKeys()
    {
        var keyboard = new Keyboard();

        keyboard.UseInjectedInputOnly();
        keyboard.Update(new KeyboardState(Keys.A));

        keyboard.KeyDown(Keys.A).ShouldBeFalse();
        keyboard.KeyPushed(Keys.A).ShouldBeFalse();
    }

    #endregion

    #region Mouse

    static MouseState HardwareMouse(int x, int y, bool left = false, bool right = false, int wheel = 0) =>
        new MouseState(x, y, wheel,
            left ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
            right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);

    [Fact]
    public void Mouse_NoInjection_ReportsHardwareState()
    {
        var mouse = new Mouse(System.IntPtr.Zero);

        mouse.Update(1 / 60f, 1, HardwareMouse(10, 20, left: true));

        mouse.X.ShouldBe(10);
        mouse.Y.ShouldBe(20);
        mouse.ButtonPushed(Mouse.MouseButtons.LeftButton).ShouldBeTrue();
        mouse.ButtonDown(Mouse.MouseButtons.LeftButton).ShouldBeTrue();
    }

    [Fact]
    public void Mouse_Inject_SetsPositionAndButtonsPushedThenDownThenReleased()
    {
        var mouse = new Mouse(System.IntPtr.Zero);

        mouse.Inject(30, 40, primary: true, secondary: false);
        mouse.Update(1 / 60f, 1, HardwareMouse(500, 600, right: true));
        mouse.X.ShouldBe(30);
        mouse.Y.ShouldBe(40);
        mouse.ButtonPushed(Mouse.MouseButtons.LeftButton).ShouldBeTrue();
        mouse.ButtonDown(Mouse.MouseButtons.RightButton).ShouldBeFalse();

        mouse.Update(1 / 60f, 2, HardwareMouse(500, 600, right: true));
        mouse.ButtonPushed(Mouse.MouseButtons.LeftButton).ShouldBeFalse();
        mouse.ButtonDown(Mouse.MouseButtons.LeftButton).ShouldBeTrue();

        mouse.Inject(30, 40, primary: false, secondary: true);
        mouse.Update(1 / 60f, 3, HardwareMouse(500, 600));
        mouse.ButtonReleased(Mouse.MouseButtons.LeftButton).ShouldBeTrue();
        mouse.ButtonPushed(Mouse.MouseButtons.RightButton).ShouldBeTrue();
    }

    [Fact]
    public void Mouse_Inject_HoldsScrollWheel()
    {
        var mouse = new Mouse(System.IntPtr.Zero);
        mouse.Update(1 / 60f, 1, HardwareMouse(0, 0, wheel: 120));

        mouse.Inject(5, 5, false, false);
        mouse.Update(1 / 60f, 2, HardwareMouse(0, 0, wheel: 480));

        mouse.ScrollWheelChange.ShouldBe(0);
    }

    [Fact]
    public void Mouse_UseInjectedInputOnly_IgnoresHardwareMouse()
    {
        var mouse = new Mouse(System.IntPtr.Zero);

        mouse.UseInjectedInputOnly();
        mouse.Update(1 / 60f, 1, HardwareMouse(10, 20, left: true));

        mouse.X.ShouldBe(0);
        mouse.Y.ShouldBe(0);
        mouse.ButtonDown(Mouse.MouseButtons.LeftButton).ShouldBeFalse();
    }

    #endregion

    #region Gamepad

    static GamePadState ConnectedPadWith(Buttons buttons) =>
        new GamePadState(new GamePadThumbSticks(), new GamePadTriggers(), new GamePadButtons(buttons), new GamePadDPad());

    [Fact]
    public void Gamepad_NoInjection_ReportsStatePassedToUpdate()
    {
        // Update(GamePadState) is the step the hardware read feeds into; injection does not change it.
        var pad = new Xbox360GamePad(PlayerIndex.One);

        pad.Update(ConnectedPadWith(Buttons.A));

        pad.IsConnected.ShouldBeTrue();
        pad.ButtonPushed(Xbox360GamePad.Button.A).ShouldBeTrue();
    }

    [Fact]
    public void Gamepad_InjectButton_ConnectsAndIsPushedThenDownThenReleased()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);

        pad.InjectButton(Buttons.A, true);
        pad.Update();
        pad.IsConnected.ShouldBeTrue();
        pad.ButtonPushed(Xbox360GamePad.Button.A).ShouldBeTrue();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeTrue();

        pad.Update();
        pad.ButtonPushed(Xbox360GamePad.Button.A).ShouldBeFalse();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeTrue();

        pad.InjectButton(Buttons.A, false);
        pad.Update();
        pad.ButtonReleased(Xbox360GamePad.Button.A).ShouldBeTrue();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeFalse();
    }

    [Fact]
    public void Gamepad_InjectButton_DPad_IsDown()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);

        pad.InjectButton(Buttons.DPadUp | Buttons.DPadLeft, true);
        pad.Update();

        pad.ButtonDown(Xbox360GamePad.Button.DPadUp).ShouldBeTrue();
        pad.ButtonDown(Xbox360GamePad.Button.DPadLeft).ShouldBeTrue();
        pad.ButtonDown(Xbox360GamePad.Button.DPadDown).ShouldBeFalse();
    }

    [Fact]
    public void Gamepad_InjectButton_ReplacesEarlierHardwareState()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);
        pad.Update(ConnectedPadWith(Buttons.B));

        pad.InjectButton(Buttons.A, true);
        pad.Update();

        pad.ButtonDown(Xbox360GamePad.Button.B).ShouldBeFalse();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeTrue();
    }

    [Fact]
    public void Gamepad_InjectAxis_SetsSticksAndTriggers()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);

        pad.InjectAxis(Xbox360GamePad.Axis.LeftStickX, 1);
        pad.InjectAxis(Xbox360GamePad.Axis.RightStickY, -1);
        pad.InjectAxis(Xbox360GamePad.Axis.RightTrigger, 1);
        pad.Update();

        pad.IsConnected.ShouldBeTrue();
        pad.LeftStick.Position.X.ShouldBe(1, 0.001f);
        pad.RightStick.Position.Y.ShouldBe(-1, 0.001f);
        pad.RightTrigger.Position.ShouldBe(1, 0.001f);
    }

    [Fact]
    public void Gamepad_InjectConnected_PlugsInAndUnplugs()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);

        pad.InjectConnected(true);
        pad.Update();
        pad.IsConnected.ShouldBeTrue();
        pad.WasConnectedThisFrame.ShouldBeTrue();

        pad.InjectButton(Buttons.A, true);
        pad.Update();

        pad.InjectConnected(false);
        pad.Update();
        pad.IsConnected.ShouldBeFalse();
        pad.WasDisconnectedThisFrame.ShouldBeTrue();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeFalse();
    }

    [Fact]
    public void Gamepad_UseInjectedInputOnly_ReadsAsDisconnected()
    {
        var pad = new Xbox360GamePad(PlayerIndex.One);
        pad.Update(ConnectedPadWith(Buttons.A));

        pad.UseInjectedInputOnly();
        pad.Update();

        pad.IsConnected.ShouldBeFalse();
        pad.ButtonDown(Xbox360GamePad.Button.A).ShouldBeFalse();
    }

    #endregion

    #region InputManager

    [Fact]
    public void InputManager_InjectedInputReachesInputManagerDevices()
    {
        try
        {
            InputManager.UseInjectedInputOnly();
            InputManager.IsInjectedInputOnly.ShouldBeTrue();

            var connectionEvents = new System.Collections.Generic.List<int>();
            InputManager.ControllerConnectionHandler handler = (_, args) => connectionEvents.Add(args.PlayerIndex);
            InputManager.ControllerConnectionEvent += handler;

            try
            {
                InputManager.InjectKey(Keys.Enter, true);
                InputManager.InjectCursor(12, 34, primary: true, secondary: false);
                InputManager.InjectGamepadButton(1, Buttons.Start, true);
                InputManager.InjectGamepadAxis(1, Xbox360GamePad.Axis.LeftStickY, 1);
                InputManager.Update();

                InputManager.Keyboard.KeyPushed(Keys.Enter).ShouldBeTrue();
                InputManager.Mouse.X.ShouldBe(12);
                InputManager.Mouse.Y.ShouldBe(34);
                InputManager.Mouse.ButtonPushed(Mouse.MouseButtons.LeftButton).ShouldBeTrue();
                InputManager.Xbox360GamePads[1].IsConnected.ShouldBeTrue();
                InputManager.Xbox360GamePads[1].ButtonPushed(Xbox360GamePad.Button.Start).ShouldBeTrue();
                InputManager.Xbox360GamePads[1].LeftStick.Position.Y.ShouldBe(1, 0.001f);
                InputManager.Xbox360GamePads[0].IsConnected.ShouldBeFalse();
                connectionEvents.ShouldContain(1);

                InputManager.InjectGamepadConnected(1, false);
                InputManager.Update();
                InputManager.Xbox360GamePads[1].IsConnected.ShouldBeFalse();
            }
            finally
            {
                InputManager.ControllerConnectionEvent -= handler;
            }
        }
        finally
        {
            // Put the process-wide input back to hardware for any later test.
            typeof(InputManager).GetProperty(nameof(InputManager.IsInjectedInputOnly))!.SetValue(null, false);
            InputManager.Initialize(System.IntPtr.Zero);
        }
    }

    #endregion
}
