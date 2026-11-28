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
    public int? MaximumTouchCount => 0;
    public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    public void SetTouchDisplaySize(int width, int height) { }
    public InputGamePadState GetGamePadState() => default;
    public InputKeyboardState GetKeyboardState() => keys;
    public InputMouseState GetMouseState()
    {
        var p = host.GetViewport().GetMousePosition();
        return new InputMouseState(new(p.X, p.Y), Button(MouseButton.Left), Button(MouseButton.Right), wheel);
    }
    private static InputButtonState Button(MouseButton button) => GInput.IsMouseButtonPressed(button) ? InputButtonState.Pressed : InputButtonState.Released;
    internal void Handle(global::Godot.InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse)
        {
            if (mouse.ButtonIndex == MouseButton.WheelUp) wheel += 120;
            if (mouse.ButtonIndex == MouseButton.WheelDown) wheel -= 120;
        }
        if (input is InputEventMouse pointer)
        {
            var mask = pointer.ButtonMask;
            var left = (mask & MouseButtonMask.Left) != 0 ? InputButtonState.Pressed : InputButtonState.Released;
            var right = (mask & MouseButtonMask.Right) != 0 ? InputButtonState.Pressed : InputButtonState.Released;
            events.Enqueue(InputEvent.Mouse(new(new(pointer.Position.X, pointer.Position.Y), left, right, wheel)));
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
    internal void LostFocus()
    {
        held.Clear(); events.Clear(); keys = InputKeyboardState.Empty;
        events.Enqueue(InputEvent.Keyboard(keys));
        var mouse = GetMouseState();
        events.Enqueue(InputEvent.Mouse(new(mouse.Position, InputButtonState.Released, InputButtonState.Released, wheel)));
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
