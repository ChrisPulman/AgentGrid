// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Checks isolated viewport mapping, pointer capture, text and keyboard forwarding.</summary>
[NotInParallel]
internal sealed class BrowserCanvasTests
{
    /// <summary>The ControlShiftMask test value.</summary>
    private const int ControlShiftMask = 10;

    /// <summary>The LetterboxPoint test value.</summary>
    private const int LetterboxPoint = 20;

    /// <summary>The RemoteQuarter test value.</summary>
    private const int RemoteQuarter = 25;

    /// <summary>The RemoteMidpoint test value.</summary>
    private const int RemoteMidpoint = 50;

    /// <summary>The JpegQuality test value.</summary>
    private const int JpegQuality = 80;

    /// <summary>The ViewportHeight test value.</summary>
    private const int ViewportHeight = 100;

    /// <summary>The PressY test value.</summary>
    private const int PressY = 150;

    /// <summary>The ViewportWidth test value.</summary>
    private const int ViewportWidth = 200;

    /// <summary>The WindowSize test value.</summary>
    private const int WindowSize = 400;

    /// <summary>Letterboxing excludes the margins and drag coordinates remain CSS viewport coordinates.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MapsPointerAndRejectsLetterbox() => HeadlessApp.RunAsync(static async () =>
    {
        using var canvas = new BrowserCanvas();
        var events = new List<JsonObject>();
        canvas.Mouse += events.Add;
        canvas.Present(Frame(), ViewportWidth, ViewportHeight);
        var window = new Window { Width = WindowSize, Height = WindowSize, Content = canvas };
        try
        {
            window.Show();
            window.UpdateLayout();
            window.MouseDown(new(LetterboxPoint, LetterboxPoint), MouseButton.Left);
            window.MouseUp(new(LetterboxPoint, LetterboxPoint), MouseButton.Left);
            await Assert.That(events).IsEmpty();
            window.MouseDown(new(ViewportHeight, PressY), MouseButton.Left);
            window.MouseMove(new(ViewportWidth, ViewportWidth));
            window.MouseUp(new(ViewportWidth, ViewportWidth), MouseButton.Left);
            var pressed = FindEvent(events, "mousePressed");
            var moved = FindEvent(events, "mouseMoved");
            var released = events[^1];
            await Assert.That(pressed["x"]!.GetValue<double>()).IsEqualTo(RemoteMidpoint);
            await Assert.That(pressed["y"]!.GetValue<double>()).IsEqualTo(RemoteQuarter);
            await Assert.That(moved["x"]!.GetValue<double>()).IsEqualTo(ViewportHeight);
            await Assert.That(moved["y"]!.GetValue<double>()).IsEqualTo(RemoteMidpoint);
            await Assert.That(moved["buttons"]!.GetValue<int>()).IsEqualTo(1);
            await Assert.That(released["type"]!.GetValue<string>()).IsEqualTo("mouseReleased");
            await Assert.That(released["buttons"]!.GetValue<int>()).IsEqualTo(0);
            await Assert.That(canvas.IsFocused).IsTrue();
            window.MouseWheel(new(ViewportWidth, ViewportWidth), new(0, -1));
            await Assert.That(events[^1]["type"]!.GetValue<string>()).IsEqualTo("mouseWheel");
            await Assert.That(events[^1]["deltaY"]!.GetValue<double>()).IsEqualTo(ViewportHeight);
            events.Clear();
            window.MouseWheel(new(LetterboxPoint, LetterboxPoint), new(0, -1));
            await Assert.That(events).IsEmpty();
            canvas.Clear();
            events.Clear();
            window.MouseDown(new(ViewportWidth, ViewportWidth), MouseButton.Left);
            window.MouseUp(new(ViewportWidth, ViewportWidth), MouseButton.Left);
            await Assert.That(events).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Text remains separate from special keys and escape releases local focus.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ForwardsTextAndSpecialKeys() => HeadlessApp.RunAsync(static async () =>
    {
        using var canvas = new BrowserCanvas();
        var keys = new List<JsonObject>();
        var texts = new List<string>();
        canvas.Key += keys.Add;
        canvas.Insert += texts.Add;
        canvas.Present(Frame(), ViewportWidth, ViewportHeight);
        var window = new Window { Width = WindowSize, Height = ViewportWidth, Content = canvas };
        try
        {
            window.Show();
            window.UpdateLayout();
            _ = canvas.Focus();
            var letter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A, Source = canvas };
            canvas.RaiseEvent(letter);
            await Assert.That(letter.Handled).IsFalse();
            window.KeyTextInput("aé");
            window.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(texts.Count).IsEqualTo(1);
            await Assert.That(texts[0]).IsEqualTo("aé");
            await Assert.That(keys[0]["key"]!.GetValue<string>()).IsEqualTo("a");
            await Assert.That(keys[0]["code"]!.GetValue<string>()).IsEqualTo("KeyA");
            await Assert.That(keys[0]["type"]!.GetValue<string>()).IsEqualTo("keyDown");
            await Assert.That(keys[0].ContainsKey("text")).IsFalse();
            await Assert.That(keys[1]["type"]!.GetValue<string>()).IsEqualTo("keyUp");
            keys.Clear();
            window.KeyPress(Key.Left, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.None, null);
            window.KeyRelease(Key.Left, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.None, null);
            await Assert.That(keys[0]["key"]!.GetValue<string>()).IsEqualTo("ArrowLeft");
            await Assert.That(keys[0]["modifiers"]!.GetValue<int>()).IsEqualTo(ControlShiftMask);
            await Assert.That(keys[1]["type"]!.GetValue<string>()).IsEqualTo("keyUp");
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(canvas.IsFocused).IsTrue();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(canvas.IsFocused).IsFalse();
            canvas.Clear();
            _ = canvas.Focus();
            window.KeyTextInput("ignored");
            await Assert.That(texts.Count).IsEqualTo(1);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A replaced frame retains a usable control and disposal disables input.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReplacesAndDisposesFrames() => HeadlessApp.RunAsync(static async () =>
    {
        var canvas = new BrowserCanvas();
        try
        {
            canvas.Present(Frame(), ViewportWidth, ViewportHeight);
            canvas.Present(Frame(), WindowSize, ViewportWidth);
            canvas.Clear();
            canvas.Present(Frame(), ViewportWidth, ViewportHeight);
        }
        finally
        {
            canvas.Dispose();
        }

        await Assert.That(() => canvas.Present(Frame(), ViewportWidth, ViewportHeight)).Throws<ObjectDisposedException>();
    });

    /// <summary>Finds the last event of the requested protocol type.</summary>
    /// <param name="events">The captured events.</param>
    /// <param name="type">The protocol type.</param>
    /// <returns>The matching event.</returns>
    /// <exception cref="InvalidOperationException">The requested input event was absent.</exception>
    private static JsonObject FindEvent(List<JsonObject> events, string type)
    {
        for (var index = events.Count - 1; index >= 0; index--)
        {
            if (events[index][nameof(type)]!.GetValue<string>() == type)
            {
                return events[index];
            }
        }

        throw new InvalidOperationException($"No {type} event was emitted.");
    }

    /// <summary>Creates an actual JPEG without external resources.</summary>
    /// <returns>The encoded image.</returns>
    private static byte[] Frame()
    {
        using var bitmap = new SKBitmap(ViewportWidth, ViewportHeight);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return data.ToArray();
    }
}
