using Godot;
using GInput = Godot.Input;

namespace WindEngine.Platforms.Godot;

internal sealed class GodotInput(Node2D host) : IInputSource, ITextInputHandler, IClipboardHandler
{
    private readonly HashSet<KeyCode> held = new();
    private readonly Queue<InputEvent> events = new();
    public bool SupportsOrderedInput => true;
    public bool TryDequeueInputEvent(out InputEvent value) => events.TryDequeue(out value);
    private InputKeyboardState keys = InputKeyboardState.Empty;
    private int wheel;
    private int horizontalWheel;
    private readonly Dictionary<int, InputTouch> touches = new();
    public int? MaximumTouchCount => DisplayServer.IsTouchscreenAvailable() ? null : 0;
    public IReadOnlyList<InputTouch> GetTouchState() => touches.Values.ToArray();
    public void SetTouchDisplaySize(int width, int height) { }
    private static readonly (JoyButton Button, InputGamePadButtons Flag)[] PadButtons =
    [
        (JoyButton.A, InputGamePadButtons.A), (JoyButton.B, InputGamePadButtons.B),
        (JoyButton.X, InputGamePadButtons.X), (JoyButton.Y, InputGamePadButtons.Y),
        (JoyButton.Start, InputGamePadButtons.Start), (JoyButton.Back, InputGamePadButtons.Back),
        (JoyButton.LeftStick, InputGamePadButtons.LeftStick), (JoyButton.RightStick, InputGamePadButtons.RightStick),
        (JoyButton.LeftShoulder, InputGamePadButtons.LeftShoulder), (JoyButton.RightShoulder, InputGamePadButtons.RightShoulder),
        (JoyButton.DpadLeft, InputGamePadButtons.DPadLeft), (JoyButton.DpadRight, InputGamePadButtons.DPadRight),
        (JoyButton.DpadUp, InputGamePadButtons.DPadUp), (JoyButton.DpadDown, InputGamePadButtons.DPadDown)
    ];
    public bool SupportsGamepadVibration => true;
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
        new(true, GInput.GetJoyName(state.DeviceId), GInput.HasJoyVibration(state.DeviceId) ? GamepadRumble.DualMotor : GamepadRumble.None);
    public void SetGamepadVibration(int id, TimeSpan duration) => SetGamepadVibration(id, 0.5f, 0.5f, duration);
    public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
    {
        if (!GInput.HasJoyVibration(id)) return false;
        if (duration <= TimeSpan.Zero || (low == 0 && high == 0)) GInput.StopJoyVibration(id);
        else GInput.StartJoyVibration(id, high, low, (float)Math.Clamp(duration.TotalSeconds, 0.001, 5));
        return true;
    }
    public InputGamePadState GetGamePadState() => GetGamePads()[0];
    public InputGamePadFrame GetGamePads()
    {
        InputGamePadFrame frame = default;
        int slot = 0;
        foreach (int id in GInput.GetConnectedJoypads())
        {
            InputGamePadButtons buttons = default;
            foreach (var (button, flag) in PadButtons)
                if (GInput.IsJoyButtonPressed(id, button)) buttons |= flag;
            frame[slot++] = new InputGamePadState(id, buttons,
                new(GInput.GetJoyAxis(id, JoyAxis.LeftX), -GInput.GetJoyAxis(id, JoyAxis.LeftY)),
                GInput.GetJoyAxis(id, JoyAxis.TriggerLeft), GInput.GetJoyAxis(id, JoyAxis.TriggerRight),
                new(GInput.GetJoyAxis(id, JoyAxis.RightX), -GInput.GetJoyAxis(id, JoyAxis.RightY)));
            if (slot == InputGamePadFrame.Capacity) break;
        }
        return frame;
    }
    public InputKeyboardState GetKeyboardState() => keys;
    public InputMouseState GetMouseState()
    {
        var p = host.GetViewport().GetMousePosition();
        return new InputMouseState(new(p.X, p.Y), Button(MouseButton.Left), Button(MouseButton.Right), wheel)
        {
            MiddleButton = Button(MouseButton.Middle), XButton1 = Button(MouseButton.Xbutton1),
            XButton2 = Button(MouseButton.Xbutton2), HorizontalScrollWheelValue = horizontalWheel
        };
    }
    private static InputButtonState Button(MouseButton button) => GInput.IsMouseButtonPressed(button) ? InputButtonState.Pressed : InputButtonState.Released;
    internal void Handle(global::Godot.InputEvent input)
    {
        if (input is InputEventScreenTouch finger)
            Touch(finger.Index, finger.Position, finger.Canceled ? InputTouchState.Invalid : finger.Pressed ? InputTouchState.Pressed : InputTouchState.Released);
        if (input is InputEventScreenDrag drag)
            Touch(drag.Index, drag.Position, InputTouchState.Moved);
        if (input is InputEventMouseButton { Pressed: true } mouse)
        {
            if (mouse.ButtonIndex == MouseButton.WheelLeft) horizontalWheel -= 120;
            if (mouse.ButtonIndex == MouseButton.WheelRight) horizontalWheel += 120;
            if (mouse.ButtonIndex == MouseButton.WheelUp) wheel += 120;
            if (mouse.ButtonIndex == MouseButton.WheelDown) wheel -= 120;
        }
        if (input is InputEventMouse pointer)
        {
            var mask = pointer.ButtonMask;
            var left = (mask & MouseButtonMask.Left) != 0 ? InputButtonState.Pressed : InputButtonState.Released;
            var right = (mask & MouseButtonMask.Right) != 0 ? InputButtonState.Pressed : InputButtonState.Released;
            events.Enqueue(InputEvent.Mouse(new InputMouseState(new(pointer.Position.X, pointer.Position.Y), left, right, wheel)
            {
                MiddleButton = (mask & MouseButtonMask.Middle) != 0 ? InputButtonState.Pressed : default,
                XButton1 = (mask & MouseButtonMask.MbXbutton1) != 0 ? InputButtonState.Pressed : default,
                XButton2 = (mask & MouseButtonMask.MbXbutton2) != 0 ? InputButtonState.Pressed : default,
                HorizontalScrollWheelValue = horizontalWheel
            }));
        }
        if (input is not InputEventKey key) return;
        var mapped = key.Keycode switch {
            >= Key.Space and <= Key.Asciitilde => (KeyCode)(int)key.Keycode,
            >= Key.F1 and <= Key.F12 => KeyCode.F1 + (int)(key.Keycode - Key.F1),
            Key.Enter or Key.KpEnter => KeyCode.Return, Key.Escape => KeyCode.Escape, Key.Tab => KeyCode.Tab,
            Key.Backspace => KeyCode.Back, Key.Left => KeyCode.Left, Key.Right => KeyCode.Right, Key.Up => KeyCode.Up, Key.Down => KeyCode.Down,
            Key.Home => KeyCode.Home, Key.End => KeyCode.End, Key.Pageup => KeyCode.Prior, Key.Pagedown => KeyCode.Next,
            Key.Delete => KeyCode.Delete, Key.Insert => KeyCode.Insert, Key.Shift => KeyCode.Shift, Key.Ctrl => KeyCode.Control, Key.Alt => KeyCode.Menu,
            _ => (KeyCode)0 };
        if (mapped != 0 && (key.Pressed ? held.Add(mapped) : held.Remove(mapped)))
        {
            keys = new InputKeyboardState(held);
            events.Enqueue(InputEvent.Keyboard(keys));
        }
        if (Enabled && key.Pressed && key.Unicode >= 32 && !key.CtrlPressed && !key.MetaPressed)
            TextInput?.Invoke(this, new TextInputReceivedEventArgs(char.ConvertFromUtf32((int)key.Unicode)));
    }
    private void Touch(int id, global::Godot.Vector2 point, InputTouchState state)
    {
        InputPoint position = new(point.X, point.Y);
        bool tracked = touches.TryGetValue(id, out var previous);
        if (!tracked && state != InputTouchState.Pressed) return;
        InputTouch touch = new(id, position, tracked ? previous.Position : position, tracked, state);
        if (state is InputTouchState.Invalid or InputTouchState.Released) touches.Remove(id);
        else touches[id] = touch;
        events.Enqueue(InputEvent.Touch(touch));
    }
    internal void LostFocus()
    {
        held.Clear(); events.Clear(); keys = InputKeyboardState.Empty;
        touches.Clear();
        events.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
    }
    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight => 0;
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    public event EventHandler<TextCompositionEventArgs> TextComposition;
    internal void UpdateComposition()
    {
        if (!Enabled) return;
        var text = DisplayServer.ImeGetText();
        var selection = DisplayServer.ImeGetSelection();
        TextComposition?.Invoke(this,new TextCompositionEventArgs(text, selection.X, selection.Y));
    }
    public void StartTextInput(TextInputState state) { Enabled = true; DisplayServer.WindowSetImeActive(true); UpdateTextInputState(state); }
    public void UpdateTextInputState(TextInputState state) => DisplayServer.WindowSetImePosition(new(state.CaretRectangle.X, state.CaretRectangle.Y + state.CaretRectangle.Height));
    public void StopTextInput() { Enabled = false; DisplayServer.WindowSetImeActive(false); }
    public string GetClipboardText() => DisplayServer.ClipboardGet();
    public void SetClipboardText(string text) => DisplayServer.ClipboardSet(text ?? "");
}
