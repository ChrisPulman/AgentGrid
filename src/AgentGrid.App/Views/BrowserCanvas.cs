// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using InputKey = Avalonia.Input.Key;

namespace AgentGrid.App.Views;

/// <summary>Displays an isolated browser viewport and translates local input into CDP parameters.</summary>
internal sealed class BrowserCanvas : Control, IDisposable
{
    /// <summary>The protocol modifier property.</summary>
    private const string ModifiersParameter = "modifiers";

    /// <summary>CSS pixels per logical wheel step.</summary>
    private const int WheelPixels = 100;

    /// <summary>Divisor for a centered offset.</summary>
    private const int CenterDivisor = 2;

    /// <summary>The control modifier bit and right button bit.</summary>
    private const int ControlBit = 2;

    /// <summary>The meta modifier bit and middle button bit.</summary>
    private const int MetaBit = 4;

    /// <summary>The shift modifier bit.</summary>
    private const int ShiftBit = 8;

    /// <summary>The Windows virtual key code for Backspace.</summary>
    private const int VkBackspace = 8;

    /// <summary>The Windows virtual key code for Tab.</summary>
    private const int VkTab = 9;

    /// <summary>The Windows virtual key code for Enter.</summary>
    private const int VkEnter = 13;

    /// <summary>The Windows virtual key code for Shift.</summary>
    private const int VkShift = 16;

    /// <summary>The Windows virtual key code for Control.</summary>
    private const int VkControl = 17;

    /// <summary>The Windows virtual key code for Alt.</summary>
    private const int VkAlt = 18;

    /// <summary>The Windows virtual key code for Escape.</summary>
    private const int VkEscape = 27;

    /// <summary>The Windows virtual key code for PageUp.</summary>
    private const int VkPageUp = 33;

    /// <summary>The Windows virtual key code for PageDown.</summary>
    private const int VkPageDown = 34;

    /// <summary>The Windows virtual key code for End.</summary>
    private const int VkEnd = 35;

    /// <summary>The Windows virtual key code for Home.</summary>
    private const int VkHome = 36;

    /// <summary>The Windows virtual key code for Left.</summary>
    private const int VkLeft = 37;

    /// <summary>The Windows virtual key code for Up.</summary>
    private const int VkUp = 38;

    /// <summary>The Windows virtual key code for Right.</summary>
    private const int VkRight = 39;

    /// <summary>The Windows virtual key code for Down.</summary>
    private const int VkDown = 40;

    /// <summary>The Windows virtual key code for Insert.</summary>
    private const int VkInsert = 45;

    /// <summary>The Windows virtual key code for Delete.</summary>
    private const int VkDelete = 46;

    /// <summary>The Windows virtual key code for DigitZero.</summary>
    private const int VkDigitZero = 48;

    /// <summary>The Windows virtual key code for LetterA.</summary>
    private const int VkLetterA = 65;

    /// <summary>The Windows virtual key code for LeftMeta.</summary>
    private const int VkLeftMeta = 91;

    /// <summary>The Windows virtual key code for RightMeta.</summary>
    private const int VkRightMeta = 92;

    /// <summary>The Windows virtual key code for FunctionOne.</summary>
    private const int VkFunctionOne = 112;

    /// <summary>Keys forwarded as protocol key events instead of normal text.</summary>
    private static readonly HashSet<InputKey> _specialKeys =
    [
        InputKey.Back, InputKey.Return, InputKey.Tab, InputKey.Escape, InputKey.Delete, InputKey.Insert,
        InputKey.Home, InputKey.End, InputKey.PageUp, InputKey.PageDown, InputKey.Left, InputKey.Right,
        InputKey.Up, InputKey.Down, InputKey.LeftCtrl, InputKey.RightCtrl, InputKey.LeftShift, InputKey.RightShift,
        InputKey.LeftAlt, InputKey.RightAlt, InputKey.LWin, InputKey.RWin,
    ];

    /// <summary>Remote keys that must be released when local focus leaves.</summary>
    private readonly Dictionary<InputKey, (string Key, string Code, int VirtualKey)> _pressedKeys = [];

    /// <summary>The currently owned frame.</summary>
    private Bitmap? _frame;

    /// <summary>The remote viewport dimensions.</summary>
    private Size _viewport;

    /// <summary>The active captured mouse button.</summary>
    private string? _button;

    /// <summary>The last valid remote pointer position.</summary>
    private Point _last;

    /// <summary>Whether resources have been released.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="BrowserCanvas"/> class.</summary>
    public BrowserCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Gets or sets the callback receiving parameters for Input.dispatchMouseEvent.</summary>
    internal Action<JsonObject>? Mouse { get; set; }

    /// <summary>Gets or sets the callback receiving parameters for Input.dispatchKeyEvent.</summary>
    internal Action<JsonObject>? Key { get; set; }

    /// <summary>Gets or sets the callback receiving normal text for Input.insertText.</summary>
    internal Action<string>? Insert { get; set; }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Black, null, new(Bounds.Size));
        if (_frame is { } frame)
        {
            context.DrawImage(frame, new(frame.Size), Destination());
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Clear();
        Mouse = null;
        Key = null;
        Insert = null;
    }

    /// <summary>Replaces the owned frame on the UI thread.</summary>
    /// <param name="jpeg">The encoded image.</param>
    /// <param name="viewportWidth">The browser viewport width in CSS pixels.</param>
    /// <param name="viewportHeight">The browser viewport height in CSS pixels.</param>
    internal void Present(byte[] jpeg, int viewportWidth, int viewportHeight)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ArgumentNullException.ThrowIfNull(jpeg);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        using var stream = new MemoryStream(jpeg, false);
        var frame = new Bitmap(stream);
        var previous = _frame;
        _frame = frame;
        _viewport = new(viewportWidth, viewportHeight);
        previous?.Dispose();
        InvalidateVisual();
    }

    /// <summary>Releases the visible frame and stops forwarding input.</summary>
    internal void Clear()
    {
        Dispatcher.UIThread.VerifyAccess();
        ReleaseButton();
        ReleaseKeys();
        _frame?.Dispose();
        _frame = null;
        _viewport = default;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Map(e.GetPosition(this), out var point))
        {
            return;
        }

        var properties = e.GetCurrentPoint(this).Properties;
        var button = properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => "left",
            PointerUpdateKind.RightButtonPressed => "right",
            PointerUpdateKind.MiddleButtonPressed => "middle",
            _ => null,
        };
        if (button is null)
        {
            return;
        }

        _ = Focus();
        _button = button;
        _last = point;
        e.Pointer.Capture(this);
        EmitMouse("mousePressed", point, button, e.KeyModifiers, e.ClickCount);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!Map(e.GetPosition(this), out var point))
        {
            return;
        }

        _last = point;
        EmitMouse("mouseMoved", point, _button ?? "none", e.KeyModifiers);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_button is not { } button)
        {
            return;
        }

        if (Map(e.GetPosition(this), out var point))
        {
            _last = point;
        }

        _button = null;
        EmitMouse("mouseReleased", _last, button, e.KeyModifiers, 1);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        ReleaseButton();
    }

    /// <inheritdoc/>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Map(e.GetPosition(this), out var point))
        {
            var parameters = MouseParameters("mouseWheel", point, "none", e.KeyModifiers, 0);
            parameters["deltaX"] = -e.Delta.X * WheelPixels;
            parameters["deltaY"] = -e.Delta.Y * WheelPixels;
            Mouse?.Invoke(parameters);
        }

        // Scrolling over this surface must never scroll the containing task view.
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        ForwardKey(e, "keyDown");
        if (e.Key == InputKey.Escape)
        {
            _ = TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        ForwardKey(e, "keyUp");
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_frame is null || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        Insert?.Invoke(e.Text);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        ReleaseButton();
        ReleaseKeys();
    }

    /// <summary>Converts local modifiers to CDP bits.</summary>
    /// <param name="value">The local modifiers.</param>
    /// <returns>The CDP mask.</returns>
    private static int Modifiers(KeyModifiers value) =>
        ((value & KeyModifiers.Alt) != 0 ? 1 : 0)
        | ((value & KeyModifiers.Control) != 0 ? ControlBit : 0)
        | ((value & KeyModifiers.Meta) != 0 ? MetaBit : 0)
        | ((value & KeyModifiers.Shift) != 0 ? ShiftBit : 0);

    /// <summary>Maps local key names to the browser DOM vocabulary.</summary>
    /// <param name="key">The local key.</param>
    /// <returns>The DOM key.</returns>
    private static string KeyName(InputKey key) => key switch
    {
        InputKey.Back => "Backspace",
        InputKey.Return => "Enter",
        InputKey.Left => "ArrowLeft",
        InputKey.Right => "ArrowRight",
        InputKey.Up => "ArrowUp",
        InputKey.Down => "ArrowDown",
        InputKey.LWin or InputKey.RWin => "Meta",
        InputKey.LeftCtrl or InputKey.RightCtrl => "Control",
        InputKey.LeftShift or InputKey.RightShift => "Shift",
        InputKey.LeftAlt or InputKey.RightAlt => "Alt",
        _ => key.ToString(),
    };

    /// <summary>Maps keys to the platform independent Windows key codes accepted by CDP.</summary>
    /// <param name="key">The local key.</param>
    /// <returns>The virtual key code, or zero when unavailable.</returns>
    private static int VirtualKey(InputKey key) => key switch
    {
        InputKey.Back => VkBackspace,
        InputKey.Tab => VkTab,
        InputKey.Return => VkEnter,
        InputKey.LeftShift or InputKey.RightShift => VkShift,
        InputKey.LeftCtrl or InputKey.RightCtrl => VkControl,
        InputKey.LeftAlt or InputKey.RightAlt => VkAlt,
        InputKey.Escape => VkEscape,
        InputKey.Space => ' ',
        InputKey.PageUp => VkPageUp,
        InputKey.PageDown => VkPageDown,
        InputKey.End => VkEnd,
        InputKey.Home => VkHome,
        InputKey.Left => VkLeft,
        InputKey.Up => VkUp,
        InputKey.Right => VkRight,
        InputKey.Down => VkDown,
        InputKey.Insert => VkInsert,
        InputKey.Delete => VkDelete,
        InputKey.LWin => VkLeftMeta,
        InputKey.RWin => VkRightMeta,
        >= InputKey.A and <= InputKey.Z => VkLetterA + (int)key - (int)InputKey.A,
        >= InputKey.D0 and <= InputKey.D9 => VkDigitZero + (int)key - (int)InputKey.D0,
        >= InputKey.F1 and <= InputKey.F24 => VkFunctionOne + (int)key - (int)InputKey.F1,
        _ => 0,
    };

    /// <summary>Uses the active keyboard layout for printable keys and DOM names for shortcuts.</summary>
    /// <param name="e">The local key event.</param>
    /// <returns>The DOM key, or null for text-only input methods.</returns>
    private static string? BrowserKey(KeyEventArgs e)
    {
        if (_specialKeys.Contains(e.Key) || e.Key is >= InputKey.F1 and <= InputKey.F24)
        {
            return KeyName(e.Key);
        }

        if (e.KeySymbol is { Length: 1 } symbol && !char.IsControl(symbol[0]))
        {
            return symbol;
        }

        return e.Key switch
        {
            >= InputKey.A and <= InputKey.Z => (e.KeyModifiers & KeyModifiers.Shift) == 0 ? e.Key.ToString().ToLowerInvariant() : e.Key.ToString(),
            >= InputKey.D0 and <= InputKey.D9 => e.Key.ToString()[1..],
            InputKey.Space => " ",
            _ when (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 => KeyName(e.Key),
            _ => null,
        };
    }

    /// <summary>Identifies the physical key independently of the typed symbol.</summary>
    /// <param name="e">The local key event.</param>
    /// <returns>The DOM code where available.</returns>
    private static string BrowserCode(KeyEventArgs e) => e.PhysicalKey switch
    {
        >= PhysicalKey.A and <= PhysicalKey.Z => $"Key{e.PhysicalKey}",
        PhysicalKey.None when e.Key is >= InputKey.A and <= InputKey.Z => $"Key{e.Key}",
        PhysicalKey.None when e.Key is >= InputKey.D0 and <= InputKey.D9 => $"Digit{e.Key.ToString()[1..]}",
        PhysicalKey.None => string.Empty,
        _ => e.PhysicalKey.ToString(),
    };

    /// <summary>Prevents held remote modifiers from surviving a local focus change.</summary>
    private void ReleaseKeys()
    {
        foreach (var pair in _pressedKeys)
        {
            Key?.Invoke(new JsonObject { ["type"] = "keyUp", ["key"] = pair.Value.Key, ["code"] = pair.Value.Code, ["windowsVirtualKeyCode"] = pair.Value.VirtualKey, [ModifiersParameter] = 0 });
        }

        _pressedKeys.Clear();
    }

    /// <summary>Computes the letterboxed viewport rectangle.</summary>
    /// <returns>The image destination.</returns>
    private Rect Destination()
    {
        if (_viewport.Width <= 0 || _viewport.Height <= 0)
        {
            return default;
        }

        var scale = Math.Min(Bounds.Width / _viewport.Width, Bounds.Height / _viewport.Height);
        var size = new Size(_viewport.Width * scale, _viewport.Height * scale);
        return new((Bounds.Width - size.Width) / CenterDivisor, (Bounds.Height - size.Height) / CenterDivisor, size.Width, size.Height);
    }

    /// <summary>Maps a local point while excluding the letterbox.</summary>
    /// <param name="local">The local point.</param>
    /// <param name="remote">The mapped CSS point.</param>
    /// <returns>Whether the point is inside the viewport.</returns>
    private bool Map(Point local, out Point remote)
    {
        var destination = Destination();
        remote = default;
        if (_frame is null || destination.Width <= 0 || destination.Height <= 0 || local.X < destination.X || local.Y < destination.Y || local.X >= destination.Right || local.Y >= destination.Bottom)
        {
            return false;
        }

        remote = new((local.X - destination.X) * _viewport.Width / destination.Width, (local.Y - destination.Y) * _viewport.Height / destination.Height);
        return true;
    }

    /// <summary>Releases a remote drag when local capture is lost.</summary>
    private void ReleaseButton()
    {
        if (_button is not { } button)
        {
            return;
        }

        _button = null;
        EmitMouse("mouseReleased", _last, button, KeyModifiers.None, 1);
    }

    /// <summary>Emits one pointer event.</summary>
    /// <param name="type">The CDP event type.</param>
    /// <param name="point">The CSS point.</param>
    /// <param name="button">The CDP button.</param>
    /// <param name="modifiers">The local modifiers.</param>
    /// <param name="clicks">The click count.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EmitMouse(string type, Point point, string button, KeyModifiers modifiers, int clicks = 0) => Mouse?.Invoke(MouseParameters(type, point, button, modifiers, clicks));

    /// <summary>Creates CDP pointer parameters.</summary>
    /// <param name="type">The event type.</param>
    /// <param name="point">The CSS point.</param>
    /// <param name="button">The button.</param>
    /// <param name="modifiers">The modifiers.</param>
    /// <param name="clicks">The click count.</param>
    /// <returns>The protocol parameters.</returns>
    private JsonObject MouseParameters(string type, Point point, string button, KeyModifiers modifiers, int clicks) => new()
    {
        [nameof(type)] = type,
        ["x"] = point.X,
        ["y"] = point.Y,
        [nameof(button)] = button,
        ["buttons"] = _button switch { "left" => 1, "right" => ControlBit, "middle" => MetaBit, _ => 0 },
        [ModifiersParameter] = Modifiers(modifiers),
        ["clickCount"] = clicks,
    };

    /// <summary>Forwards keyboard events without text. Only committed text input inserts characters.</summary>
    /// <param name="e">The local key event.</param>
    /// <param name="type">The protocol event type.</param>
    private void ForwardKey(KeyEventArgs e, string type)
    {
        if (_frame is null)
        {
            return;
        }

        var down = type == "keyDown";

        // Windows generates TextInput only when the printable key down is left unhandled.
        e.Handled = !down || _specialKeys.Contains(e.Key) || e.Key is >= InputKey.F1 and <= InputKey.F24
            || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;
        var repeat = false;
        (string Key, string Code, int VirtualKey) press;
        if (down)
        {
            var key = BrowserKey(e);
            if (key is null)
            {
                return;
            }

            press = (key, BrowserCode(e), VirtualKey(e.Key));
            repeat = !_pressedKeys.TryAdd(e.Key, press);
        }
        else if (!_pressedKeys.Remove(e.Key, out press))
        {
            return;
        }

        Key?.Invoke(new JsonObject
        {
            [nameof(type)] = type,
            ["key"] = press.Key,
            ["code"] = press.Code,
            ["windowsVirtualKeyCode"] = press.VirtualKey,
            ["autoRepeat"] = repeat,
            [ModifiersParameter] = Modifiers(e.KeyModifiers),
        });
    }
}
