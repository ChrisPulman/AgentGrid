// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core.Wire;
using XTerm;
using XTerm.Options;

namespace AgentGrid.App.ViewModels;

/// <summary>Keeps the live VT screen independent of the selectable transcript.</summary>
internal sealed partial class TerminalPaneViewModel
{
    /// <summary>Host operation for synchronizing the screen dimensions.</summary>
    private const string ResizeOperation = "resize";

    /// <summary>Upper bound for retained terminal history in lines.</summary>
    private const int HistoryLines = 2000;

    /// <summary>Serializes typed input and resize operations after outstanding host reads.</summary>
    private Task _direct = Task.CompletedTask;

    /// <summary>Whether this session fell back to its transcript.</summary>
    private bool _screenFailed;

    /// <summary>Invalidates queued input when the connection becomes uncertain.</summary>
    private int _generation;

    /// <summary>Whether the user is reviewing the plain text output.</summary>
    private bool _review;

    /// <summary>Gets whether the live terminal is displayed.</summary>
    public bool Live => Screen is not null && !_review;

    /// <summary>Gets whether a running terminal can change views.</summary>
    public bool HasScreen => Screen is not null;

    /// <summary>Gets whether to offer returning to the live screen.</summary>
    public bool Reviewing => HasScreen && _review;

    /// <summary>Gets the next view's name.</summary>
    public string ViewAction => Live ? "Review transcript and command tools" : "Return to live terminal";

    /// <summary>Gets the terminal emulator retained across tab switches.</summary>
    internal Terminal? Screen { get; private set; }

    /// <summary>Switches views without restarting the PTY.</summary>
    internal void ToggleScreen()
    {
        _review = !_review;
        NotifyScreen();
    }

    /// <summary>Queues input in keystroke order and never transfers it to a replacement session.</summary>
    /// <param name="text">Literal input or a VT key sequence.</param>
    /// <returns>Completion of the ordered input.</returns>
    internal Task TypeAsync(string text)
    {
        if (Live && CanSend && text.Length > 0)
        {
            _direct = ForwardAsync(_direct, _generation, "send", text);
        }

        return _direct;
    }

    /// <summary>Fits the host PTY to the live view.</summary>
    /// <param name="columns">Visible columns.</param>
    /// <param name="rows">Visible rows.</param>
    /// <returns>Completion of the resize.</returns>
    internal Task FitAsync(int columns, int rows)
    {
        columns = Math.Clamp(columns, MinimumColumns, MaximumColumns);
        rows = Math.Clamp(rows, MinimumRows, DefaultColumns);
        if (Live && CanSend && _direct.IsCompleted && Screen is { } screen && (screen.Cols != columns || screen.Rows != rows))
        {
            Columns = columns.ToString(CultureInfo.InvariantCulture);
            Rows = rows.ToString(CultureInfo.InvariantCulture);
            _direct = ForwardAsync(_direct, _generation, ResizeOperation, string.Empty);
        }

        return _direct;
    }

    /// <summary>Applies ordered terminal actions to the same connected session.</summary>
    /// <param name="previous">The preceding action.</param>
    /// <param name="generation">The original input stream.</param>
    /// <param name="operation">The terminal operation.</param>
    /// <param name="text">The input payload.</param>
    /// <returns>Completion of the host call.</returns>
    private async Task ForwardAsync(Task previous, int generation, string operation, string text)
    {
        await previous;
        await _poll;
        if (generation == _generation && CanSend && !await CallAsync(operation, text, direct: true))
        {
            StopDirectInput();
        }
    }

    /// <summary>Stops pending keystrokes and makes the session status visible.</summary>
    private void StopDirectInput()
    {
        _generation++;
        if (Live)
        {
            ToggleScreen();
        }
    }

    /// <summary>Feeds unmodified output to the terminal before transcript filtering.</summary>
    /// <param name="reply">The latest PTY data.</param>
    /// <param name="request">The acknowledged request.</param>
    private void UpdateScreen(TerminalReply reply, TerminalRequest request)
    {
        if (_closed)
        {
            EndScreen();
            return;
        }

        if (_screenFailed || reply.Error.Length > 0)
        {
            return;
        }

        try
        {
            ApplyScreen(reply, request);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            EndScreen();
            _screenFailed = true;
            Status = $"Live terminal unavailable. Using the transcript. {error.Message}";
        }
    }

    /// <summary>Applies screen changes independently of host acknowledgements.</summary>
    /// <param name="reply">Host output and truncation state.</param>
    /// <param name="request">Requested terminal geometry.</param>
    private void ApplyScreen(TerminalReply reply, TerminalRequest request)
    {
        if (Screen is null)
        {
            Screen = new(new TerminalOptions
            {
                Cols = request.Columns,
                Rows = request.Rows,
                Scrollback = HistoryLines,
                ClipboardReadEnabled = false,
                ClipboardWriteEnabled = false,
                SixelEnabled = false,
                KittyGraphicsEnabled = false,
                ITerm2ImagesEnabled = false,
                KittyNotificationsEnabled = false,
            });
            _review = false;
            NotifyScreen();
        }

        if (request.Operation == ResizeOperation)
        {
            Screen.Resize(request.Columns, request.Rows);
        }

        if (reply.Truncated)
        {
            Screen.Reset();
        }

        if (reply.Output.Length > 0)
        {
            Screen.Write(reply.Output);
        }

        if (reply.Output.Length > 0 || request.Operation == ResizeOperation || reply.Truncated)
        {
            Raise(nameof(Screen));
        }
    }

    /// <summary>Releases the terminal parser and cancels queued keystrokes.</summary>
    private void EndScreen()
    {
        _generation++;
        Screen?.Dispose();
        Screen = null;
        NotifyScreen();
    }

    /// <summary>Refreshes only the visible view and its toggle.</summary>
    private void NotifyScreen()
    {
        Raise(nameof(Live));
        Raise(nameof(HasScreen));
        Raise(nameof(Reviewing));
        Raise(nameof(ViewAction));
        Raise(nameof(Screen));
    }
}
