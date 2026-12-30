// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XTerm;

namespace AgentGrid.App.Views;

/// <summary>Displays a live PTY through its existing authenticated terminal pane.</summary>
internal sealed partial class TerminalSurface : Control
{
    /// <summary>Width of one terminal column in device independent pixels.</summary>
    private const double CellWidth = 8.5;

    /// <summary>Height of a complete row.</summary>
    private const double CellHeight = 18;

    /// <summary>Lines per wheel step.</summary>
    private const int WheelLines = 3;

    /// <summary>Polling period while the user is interacting with this surface.</summary>
    private const int FrameMilliseconds = 80;

    /// <summary>The visible screen's update timer.</summary>
    private readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(FrameMilliseconds) };

    /// <summary>Currently bound pane, detached when the control leaves the visual tree.</summary>
    private TerminalPaneViewModel? _pane;

    /// <summary>Initializes a new instance of the <see cref="TerminalSurface"/> class.</summary>
    public TerminalSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        _frames.Tick += Refresh;
        DataContextChanged += (_, _) => Bind(this.IsAttachedToVisualTree() ? DataContext as TerminalPaneViewModel : null);
    }

    /// <summary>Gets the active screen.</summary>
    private Terminal? Screen => _pane?.Screen;

    /// <summary>Gets or sets how far the user has scrolled into retained history.</summary>
    private int ScrollRows { get; set; }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Bind(DataContext as TerminalPaneViewModel);
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Bind(null);
        ClearRenderCache();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _ = Focus();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Screen is not { } screen)
        {
            return;
        }

        ScrollRows = Math.Clamp(ScrollRows + (Math.Sign(e.Delta.Y) * WheelLines), 0, screen.Buffer.YBase);
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || e.Text is not { Length: > 0 } text || _pane is not { Live: true } pane)
        {
            return;
        }

        ScrollRows = 0;
        e.Handled = true;
        _ = pane.TypeAsync(text);
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _pane is not { Live: true, Screen: { } screen } pane)
        {
            return;
        }

        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key is Key.T or Key.V)
        {
            e.Handled = true;
            if (e.Key == Key.T)
            {
                pane.ToggleScreen();
                FocusTranscript();
            }
            else
            {
                _ = PasteAsync(pane, screen);
            }

            return;
        }

        var sequence = TerminalKeyboard.Translate(e.Key, e.KeyModifiers, screen.ApplicationCursorKeys);
        if (sequence.Length == 0)
        {
            return;
        }

        ScrollRows = 0;
        e.Handled = true;
        _ = pane.TypeAsync(sequence);
    }

    /// <summary>Detects input requiring review before sending.</summary>
    /// <param name="text">The pasted text.</param>
    /// <returns>Whether the draft contains control characters.</returns>
    private static bool HasControls(string text)
    {
        foreach (var character in text)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Routes multiline or control-heavy pastes into the reviewable draft.</summary>
    /// <param name="pane">The target pane.</param>
    /// <param name="screen">The session at the time of the gesture.</param>
    /// <returns>The paste operation.</returns>
    private async Task PasteAsync(TerminalPaneViewModel pane, Terminal screen)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard || await clipboard.TryGetTextAsync() is not { Length: > 0 } text
            || Screen != screen || !IsFocused || !pane.Live)
        {
            return;
        }

        const int SafeLength = 4000;
        if (text.Length > SafeLength || HasControls(text))
        {
            pane.Input += text;
            pane.ToggleScreen();
            return;
        }

        ScrollRows = 0;
        await pane.TypeAsync(screen.BracketedPasteMode ? $"\u001b[200~{text}\u001b[201~" : text);
    }

    /// <summary>Hands keyboard navigation to the selectable transcript in this same pane.</summary>
    private void FocusTranscript()
    {
        if (Parent is not Grid grid)
        {
            return;
        }

        foreach (var child in grid.Children)
        {
            if (child is not TextBox { IsReadOnly: true } transcript || transcript.DataContext != _pane)
            {
                continue;
            }

            _ = transcript.Focus();
            return;
        }
    }

    /// <summary>Moves subscriptions to the pane backing this view.</summary>
    /// <param name="pane">The active pane.</param>
    private void Bind(TerminalPaneViewModel? pane)
    {
        if (_pane is not null)
        {
            _pane.PropertyChanged -= OnPaneChanged;
        }

        _pane = pane;
        if (_pane is not null)
        {
            _pane.PropertyChanged += OnPaneChanged;
        }

        ShowScreen();
    }

    /// <summary>Redraws only when the emulator changes.</summary>
    /// <param name="sender">Source pane.</param>
    /// <param name="args">Property details.</param>
    private void OnPaneChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TerminalPaneViewModel.Live))
        {
            ShowScreen();
        }
        else if (args.PropertyName == nameof(TerminalPaneViewModel.Screen))
        {
            InvalidateVisual();
        }
    }

    /// <summary>Restores the live view after launch or a transcript review.</summary>
    private void ShowScreen()
    {
        ScrollRows = 0;
        if (_pane?.Live == true)
        {
            _frames.Start();
            Dispatcher.UIThread.Post(
                static state =>
                {
                    if (state is TerminalSurface { IsEffectivelyVisible: true } surface && TopLevel.GetTopLevel(surface) is Window { IsActive: true } window
                        && (window.FocusManager?.GetFocusedElement() is not Control focused || focused.DataContext == surface._pane))
                    {
                        _ = surface.Focus();
                    }
                },
                this,
                DispatcherPriority.Loaded);
        }
        else
        {
            _frames.Stop();
        }

        InvalidateVisual();
    }

    /// <summary>Tracks actual pane size and reads without overlapping host operations.</summary>
    /// <param name="sender">Update timer.</param>
    /// <param name="args">Tick details.</param>
    private void Refresh(object? sender, EventArgs args)
    {
        if (!IsEffectivelyVisible || _pane is not { Live: true, Detached: false } pane || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        _ = pane.FitAsync((int)(Bounds.Width / CellWidth), (int)(Bounds.Height / CellHeight));
        if (IsFocused)
        {
            _ = pane.ReadAsync();
        }
    }
}
