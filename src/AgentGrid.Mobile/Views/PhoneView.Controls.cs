// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace AgentGrid.Mobile.Views;

/// <summary>Consistent phone typography, spacing and touch targets.</summary>
internal sealed partial class PhoneView
{
    /// <summary>The space between a card heading and explanation.</summary>
    private const int CardSpacing = 10;

    /// <summary>The width of an action icon's outline.</summary>
    private const double IconStrokeWidth = 1.7;

    /// <summary>The 12 device-independent layout unit.</summary>
    private const int Size12 = 12;

    /// <summary>The 13 device-independent layout unit.</summary>
    private const int Size13 = 13;

    /// <summary>The 14 device-independent layout unit.</summary>
    private const int Size14 = 14;

    /// <summary>The 15 device-independent layout unit.</summary>
    private const int Size15 = 15;

    /// <summary>The 16 device-independent layout unit.</summary>
    private const int Size16 = 16;

    /// <summary>The 17 device-independent layout unit.</summary>
    private const int Size17 = 17;

    /// <summary>The 18 device-independent layout unit.</summary>
    private const int Size18 = 18;

    /// <summary>The 20 device-independent layout unit.</summary>
    private const int Size20 = 20;

    /// <summary>The 23 device-independent layout unit.</summary>
    private const int Size23 = 23;

    /// <summary>The 24 device-independent layout unit.</summary>
    private const int Size24 = 24;

    /// <summary>The 30 device-independent layout unit.</summary>
    private const int Size30 = 30;

    /// <summary>The 32 device-independent layout unit.</summary>
    private const int Size32 = 32;

    /// <summary>The 52 device-independent layout unit.</summary>
    private const int Size52 = 52;

    /// <summary>The 400 device-independent layout unit.</summary>
    private const int Size400 = 400;

    /// <summary>The 640 device-independent layout unit.</summary>
    private const int Size640 = 640;

    /// <summary>Identifies the meaning of a touch action independently of its label.</summary>
    private enum PhoneAction
    {
        /// <summary>Enable device alerts.</summary>
        Alerts = 0,

        /// <summary>Pair a device.</summary>
        Pair = 1,

        /// <summary>Open a task.</summary>
        Task = 2,

        /// <summary>Refresh the task list.</summary>
        Refresh = 3,

        /// <summary>Discard pending messages.</summary>
        Discard = 4,

        /// <summary>Forget the paired desktop.</summary>
        Forget = 5,

        /// <summary>Cancel a pending action.</summary>
        Cancel = 6,

        /// <summary>Return to the previous view.</summary>
        Back = 7,

        /// <summary>Send a follow-up.</summary>
        Send = 8,

        /// <summary>Allow a request.</summary>
        Allow = 9,

        /// <summary>Submit answers.</summary>
        Submit = 10,

        /// <summary>Deny a request.</summary>
        Deny = 11,

        /// <summary>View changes.</summary>
        Changes = 12,

        /// <summary>Open a file.</summary>
        File = 13,

        /// <summary>Read a one-use QR code.</summary>
        Scan = 14,

        /// <summary>Choose a saved Master.</summary>
        Master = 15,

        /// <summary>Add another Master.</summary>
        AddMaster = 16,

        /// <summary>Open the official Tailscale store listing.</summary>
        NetworkStore = 17,

        /// <summary>Open notification and storage settings.</summary>
        Settings = 18,

        /// <summary>Save a follow-up for later delivery.</summary>
        Queue = 19,

        /// <summary>Jump to the current request.</summary>
        Review = 20,

        /// <summary>Resume following live replies.</summary>
        Latest = 21,
    }

    /// <summary>Shows streamed output or an explicit empty-state explanation.</summary>
    /// <param name="answer">The current desktop answer.</param>
    /// <returns>The visible answer.</returns>
    private static string AnswerText(string answer) => string.IsNullOrEmpty(answer) ? "Waiting for the next update…" : answer;

    /// <summary>Creates wrapped text with the shared phone palette.</summary>
    /// <param name="text">The visible text.</param>
    /// <param name="size">The font size in device-independent units.</param>
    /// <param name="color">The text color.</param>
    /// <returns>A wrapped text element.</returns>
    private static TextBlock Label(string text, double size, string color = "#F0F4FC") => new() { Text = text, FontSize = size, Foreground = Brush.Parse(color), TextWrapping = TextWrapping.Wrap, };

    /// <summary>Creates a named native touch-sized text editor.</summary>
    /// <param name="hint">The placeholder and accessible name.</param>
    /// <param name="multiline">Whether line breaks are accepted.</param>
    /// <returns>The native input.</returns>
    private static TextBox Input(string hint, bool multiline)
    {
        var input = new TextBox { PlaceholderText = hint, MinHeight = Size52, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(input, hint);
        return input;
    }

    /// <summary>Creates an accessible, full-width touch action.</summary>
    /// <param name="text">The action label and accessible name.</param>
    /// <param name="kind">The semantic action represented by the icon.</param>
    /// <param name="action">The explicit tap handler.</param>
    /// <returns>A touch-sized button.</returns>
    private static Button Action(string text, PhoneAction kind, Action action)
    {
        var icon = new ShapePath
        {
            Data = Geometry.Parse(ActionGeometry(kind)),
            Width = Size20,
            Height = Size20,
            Stretch = Stretch.Uniform,
            Stroke = Brush.Parse(Accent),
            StrokeThickness = IconStrokeWidth,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = Label(text, Size15);
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(label, 1);
        var content = new Grid { ColumnDefinitions = new("32,*"), Children = { icon, label } };
        var button = new Button
        {
            Content = content,
            MinHeight = Size52,
            Padding = new(Size16, Size12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Brush.Parse("#24344D"),
            CornerRadius = new(Size12),
        };
        AutomationProperties.SetName(button, text);
        ToolTip.SetTip(button, text);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Returns a compact outline for each action's meaning.</summary>
    /// <param name="kind">The action to depict.</param>
    /// <returns>The icon path.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The action is not recognized.</exception>
    private static string ActionGeometry(PhoneAction kind) => kind switch
    {
        PhoneAction.Settings => "M2,5 H6 M10,5 H18 M6,3 H10 V7 H6 Z M2,15 H11 M15,15 H18 M11,13 H15 V17 H11 Z",
        PhoneAction.NetworkStore => "M8,3 H3 V17 H17 V12 M10,10 L18,2 M11,2 H18 V9",
        PhoneAction.Alerts => "M4,14 L5,12 5,8 C5,1 15,1 15,8 L15,12 16,14 Z M8,17 L12,17",
        PhoneAction.Scan => "M2,7 V2 H7 M13,2 H18 V7 M18,13 V18 H13 M7,18 H2 V13 M6,6 H9 V9 H6 Z M12,6 H14 V8 H12 Z M6,12 H8 V14 H6 Z M11,11 H14 V14",
        PhoneAction.Master => "M2,3 H18 V14 H2 Z M10,14 V17 M6,17 H14",
        PhoneAction.AddMaster => "M3,10 H17 M10,3 V17",
        PhoneAction.Pair => "M7,12 L5,14 C2,17 0,14 3,11 L7,7 M13,8 L15,6 C18,3 20,6 17,9 L13,13 M6,10 L14,10",
        PhoneAction.Task => "M4,3 L16,3 16,17 4,17 Z M7,7 L13,7 M7,10 L13,10 M7,13 L11,13",
        PhoneAction.Refresh => "M16,8 A6,6 0 1 0 16,12 M16,3 L16,8 11,8",
        PhoneAction.Discard => "M4,5 L16,5 M7,5 L7,3 13,3 13,5 M6,6 L7,17 13,17 14,6 M9,8 L9,14 M11,8 L11,14",
        PhoneAction.Forget => "M4,3 L12,3 12,17 4,17 Z M9,10 L18,10 M15,7 L18,10 15,13",
        PhoneAction.Cancel => "M4,4 L16,16 M16,4 L4,16",
        PhoneAction.Back => "M16,10 L4,10 M9,5 L4,10 9,15",
        PhoneAction.Send => "M2,3 L18,10 2,17 5,10 Z M5,10 L18,10",
        PhoneAction.Queue => "M10,2 A8,8 0 1 1 9.99,2 Z M10,5 V10 L14,12",
        PhoneAction.Review => "M2,3 H18 V14 H10 L5,18 V14 H2 Z M10,5 V9 M10,11 V12",
        PhoneAction.Latest => "M10,2 V14 M4,8 L10,14 16,8 M3,18 H17",
        PhoneAction.Allow => "M3,10 L8,15 17,5",
        PhoneAction.Submit => "M4,3 L16,3 16,17 4,17 Z M7,9 L9,11 14,6 M7,14 L13,14",
        PhoneAction.Deny => "M10,2 A8,8 0 1 1 9.99,2 M4,4 L16,16",
        PhoneAction.Changes => "M4,3 L12,3 16,7 16,17 4,17 Z M12,3 L12,7 16,7 M7,11 L13,11 M10,8 L10,14",
        PhoneAction.File => "M5,2 L12,2 16,6 16,18 5,18 Z M12,2 L12,6 16,6 M8,10 L13,10 M8,13 L13,13",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Creates a visually grouped task or instruction card.</summary>
    /// <param name="title">The card heading.</param>
    /// <param name="text">The supporting explanation.</param>
    /// <returns>The rounded content card.</returns>
    private static Border Card(string title, string text) => new()
    {
        Background = Brush.Parse("#19263B"),
        CornerRadius = new(Size16),
        Padding = new(Size18),
        Child = new StackPanel { Spacing = CardSpacing, Children = { Label(title, Size17), Label(text, Size14, Muted) } },
    };
}
