// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AgentGrid.Mobile.Views;

/// <summary>Consistent phone typography, spacing and touch targets.</summary>
internal sealed partial class PhoneView
{
    /// <summary>The space between a card heading and explanation.</summary>
    private const int CardSpacing = 10;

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
    /// <param name="action">The explicit tap handler.</param>
    /// <returns>A touch-sized button.</returns>
    private static Button Action(string text, Action action)
    {
        var button = new Button
        {
            Content = Label(text, Size15),
            MinHeight = Size52,
            Padding = new(Size16, Size12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brush.Parse("#24344D"),
            CornerRadius = new(Size12),
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => action();
        return button;
    }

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
