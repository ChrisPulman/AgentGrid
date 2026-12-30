// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Threading;

namespace AgentGrid.Mobile.Views;

/// <summary>Keeps the phone layout above a docked software keyboard.</summary>
internal sealed partial class PhoneView
{
    /// <summary>The keyboard service for the current visual attachment.</summary>
    private IInputPane? _keyboard;

    /// <summary>Native Android inset tracking remains active when the framework does not resize.</summary>
    private bool _nativeInsets;

    /// <summary>Converts the native keyboard edge to an overlap with the actual phone view.</summary>
    /// <param name="top">Keyboard top in physical pixels, or null when closed.</param>
    internal void KeyboardTop(int? top)
    {
        if (TopLevel.GetTopLevel(this) is not { } root)
        {
            return;
        }

        _nativeInsets = true;
        var overlap = top.HasValue ? (this.PointToScreen(new(0, Bounds.Height)).Y - top.Value) / root.RenderScaling : 0;
        var inset = Math.Clamp(overlap, 0, Bounds.Height);
        if (Math.Abs(_layout.Margin.Bottom - inset) < 1 / root.RenderScaling)
        {
            return;
        }

        _layout.Margin = new(0, 0, 0, inset);
        Dispatcher.UIThread.Post(static view => ((PhoneView)view!).BringFocusedIntoView(), this, DispatcherPriority.Loaded);
    }

    /// <summary>Subscribes to the current top level's keyboard.</summary>
    private void AttachKeyboard()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        _keyboard = topLevel?.InputPane;
        if (_keyboard is null)
        {
            return;
        }

        _keyboard.StateChanged += KeyboardChanged;
        SizeChanged += KeyboardLayoutChanged;
        UpdateKeyboard(_keyboard.State, _keyboard.OccludedRect);
    }

    /// <summary>Releases the keyboard service when the view is detached.</summary>
    private void DetachKeyboard()
    {
        if (_keyboard is not null)
        {
            _keyboard.StateChanged -= KeyboardChanged;
            _keyboard = null;
            SizeChanged -= KeyboardLayoutChanged;
        }

        _nativeInsets = false;
        _layout.Margin = default;
    }

    /// <summary>Updates the visible area when the native keyboard changes.</summary>
    /// <param name="sender">The input pane.</param>
    /// <param name="args">The new keyboard state and bounds.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void KeyboardChanged(object? sender, InputPaneStateEventArgs args) => UpdateKeyboard(args.NewState, args.EndRect);

    /// <summary>Recalculates the overlap after rotation or a window resize.</summary>
    /// <param name="sender">The resized view.</param>
    /// <param name="args">The new view dimensions.</param>
    private void KeyboardLayoutChanged(object? sender, SizeChangedEventArgs args)
    {
        if (_keyboard is not null)
        {
            UpdateKeyboard(_keyboard.State, _keyboard.OccludedRect);
        }
    }

    /// <summary>Applies only the keyboard overlap within the usable view.</summary>
    /// <param name="state">The keyboard state.</param>
    /// <param name="keyboard">The keyboard bounds.</param>
    private void UpdateKeyboard(InputPaneState state, in Rect keyboard)
    {
        if (_nativeInsets)
        {
            return;
        }

        _layout.Margin = new(0, 0, 0, KeyboardOverlap(state, keyboard));
        if (state == InputPaneState.Open)
        {
            Dispatcher.UIThread.Post(static view => ((PhoneView)view!).BringFocusedIntoView(), this, DispatcherPriority.Loaded);
        }
    }

    /// <summary>Computes the bottom inset for a docked keyboard.</summary>
    /// <param name="state">The keyboard state.</param>
    /// <param name="keyboard">The keyboard bounds.</param>
    /// <returns>The overlap in logical pixels.</returns>
    private double KeyboardOverlap(InputPaneState state, in Rect keyboard)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (state != InputPaneState.Open || topLevel is null || keyboard.Width <= 0 || keyboard.Height <= 0)
        {
            return 0;
        }

        // On older Android windows, adjustResize already reduces the available height.
        if (OperatingSystem.IsAndroid() && topLevel.InsetsManager?.DisplaysEdgeToEdge == false)
        {
            return 0;
        }

        var bottom = this.TranslatePoint(new(0, Bounds.Height), topLevel);
        return bottom.HasValue ? KeyboardOverlap(keyboard, bottom.Value) : 0;
    }

    /// <summary>Measures the intersection with the bottom of the view.</summary>
    /// <param name="keyboard">The keyboard bounds.</param>
    /// <param name="bottom">The bottom-left corner in top-level coordinates.</param>
    /// <returns>The overlap in logical pixels.</returns>
    private double KeyboardOverlap(in Rect keyboard, Point bottom) =>
        keyboard.Right <= bottom.X || keyboard.Left >= bottom.X + Bounds.Width || keyboard.Bottom < bottom.Y
            ? 0
            : Math.Clamp(bottom.Y - keyboard.Top, 0, Bounds.Height);

    /// <summary>Scrolls the focused control into the resized viewport.</summary>
    private void BringFocusedIntoView()
    {
        if (_keyboard is not null && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused)
        {
            focused.BringIntoView();
        }
    }
}
