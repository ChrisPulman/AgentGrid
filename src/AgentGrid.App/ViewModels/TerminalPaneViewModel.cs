// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Tracks bounded output and ordered input for one remote shell.</summary>
/// <param name="link">The pinned host connection.</param>
/// <param name="folder">The exact project folder.</param>
/// <param name="draft">Adds selected output to the draft without submitting it.</param>
internal sealed class TerminalPaneViewModel(NodeLink link, string folder, Action<string> draft) : ViewModel
{
    /// <summary>The creation operation.</summary>
    private const string CreateOperation = "create";

    /// <summary>Closes the shell and releases its retained output.</summary>
    private const string CloseOperation = "close";

    /// <summary>The timeout in seconds for a host operation.</summary>
    private const int TimeoutSeconds = 12;

    /// <summary>The minimum terminal width.</summary>
    private const int MinimumColumns = 20;

    /// <summary>The maximum terminal width.</summary>
    private const int MaximumColumns = 300;

    /// <summary>The minimum terminal height.</summary>
    private const int MinimumRows = 5;

    /// <summary>The maximum terminal height and default width.</summary>
    private const int DefaultColumns = 100;

    /// <summary>The default terminal height.</summary>
    private const int DefaultRows = 24;

    /// <summary>The maximum retained output characters.</summary>
    private const int OutputLimit = 100_000;

    /// <summary>The output retained after trimming.</summary>
    private const int RetainedOutput = 90_000;

    /// <summary>The random session identifier size.</summary>
    private const int IdentifierBytes = 16;

    /// <summary>The interval for waiting for an outstanding call to complete.</summary>
    private const int ClosePollMilliseconds = 40;

    /// <summary>The incremental ANSI control sequence state.</summary>
    private readonly TerminalText _text = new();

    /// <summary>The client-owned session identity, also used to retry creation safely.</summary>
    private Guid _sessionId = new(RandomNumberGenerator.GetBytes(IdentifierBytes));

    /// <summary>The last consumed output cursor.</summary>
    private long _cursor;

    /// <summary>The next ordered input sequence.</summary>
    private long _sequence = 1;

    /// <summary>Current poll, so an explicit send can follow an in-flight read.</summary>
    private Task _poll = Task.CompletedTask;

    /// <summary>Whether a call is outstanding.</summary>
    private int _busy;

    /// <summary>Whether the session has been created successfully.</summary>
    private bool _started;

    /// <summary>Whether creation may have reached the host, including a lost acknowledgement.</summary>
    private bool _attempted;

    /// <summary>The command awaiting acknowledgement after a possibly interrupted send.</summary>
    private string? _pendingCommand;

    /// <summary>The input sequence assigned to that command.</summary>
    private long _pendingSequence;

    /// <summary>Whether the host reported the process closed.</summary>
    private bool _closed;

    /// <summary>Gets the supported shell identifiers.</summary>
    public static string[] Shells { get; } = ["default", "cmd", "powershell", "sh", "bash", "zsh"];

    /// <summary>Gets whether this pane can be removed from a split.</summary>
    public bool CanRemove { get; internal set => Set(ref field, value); }

    /// <summary>Gets whether the pane runs a specific program.</summary>
    public bool IsProgram
    {
        get;
        init
        {
            field = value;
            if (value)
            {
                Status = "Review the computer, permissions and program before starting.";
            }
        }
    }

    /// <summary>Gets or sets the shell chosen before starting.</summary>
    public string Shell { get; set => Set(ref field, value); } = "default";

    /// <summary>Gets or sets the command text; changing it does not execute it.</summary>
    public string Input { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets requested columns.</summary>
    public string Columns { get; set => Set(ref field, value); } = "100";

    /// <summary>Gets or sets requested rows.</summary>
    public string Rows { get; set => Set(ref field, value); } = "24";

    /// <summary>Gets the bounded plain-text scrollback.</summary>
    public string Output { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the current session state or actionable connection failure.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Choose a shell, then Start. Commands run only when you send them.";

    /// <summary>Gets a value indicating whether the session may be started.</summary>
    public bool CanStart => Volatile.Read(ref _busy) == 0 && (!_started || _closed);

    /// <summary>Gets a value indicating whether the running session accepts actions.</summary>
    public bool CanSend => Volatile.Read(ref _busy) == 0 && !Detached && _started && !_closed && _pendingCommand is null;

    /// <summary>Gets whether Send can run immediately or after the current read.</summary>
    public bool CanSubmit => CanSend || (!_poll.IsCompleted && _started && !_closed && _pendingCommand is null && !Detached);

    /// <summary>Gets a value indicating whether a read can reconnect to the same session.</summary>
    public bool CanReconnect => Volatile.Read(ref _busy) == 0 && _attempted;

    /// <summary>Gets the check for the original project draft.</summary>
    internal Func<bool>? DraftAvailable { get; init; }

    /// <summary>Gets whether this pane may still own a remote program.</summary>
    internal bool Attached => _attempted && !_closed;

    /// <summary>Gets or sets the literal launch choice.</summary>
    internal CliProfile? Profile { get; set; }

    /// <summary>Gets the task selected for handoff.</summary>
    internal Guid TaskId { get; init; }

    /// <summary>Gets the original provider identifier.</summary>
    internal string NativeSession { get; init; } = string.Empty;

    /// <summary>Gets or sets whether the user has stopped polling.</summary>
    internal bool Detached
    {
        get;
        set
        {
            field = value;
            NotifyActions();
        }
    }

    /// <summary>Gets the specialized start operation.</summary>
    private string LaunchVerb => Profile is null ? "resume" : "launch";

    /// <summary>Sends a single control key to the active program.</summary>
    /// <param name="key">Terminal key sequence.</param>
    /// <returns>The input operation.</returns>
    internal async Task KeyAsync(string key)
    {
        if (CanSend && key.Length > 0)
        {
            await CallAsync("send", key);
        }
    }

    /// <summary>Starts the selected shell after explicit user action.</summary>
    /// <returns>The creation request.</returns>
    internal async Task StartAsync()
    {
        if (!CanStart)
        {
            return;
        }

        if (_closed)
        {
            _sessionId = new(RandomNumberGenerator.GetBytes(IdentifierBytes));
            _cursor = 0;
            _sequence = 1;
            _closed = false;
            _started = false;
            _attempted = false;
            _pendingCommand = null;
            Output = string.Empty;
            _text.Reset();
        }

        await CallAsync(CreateOperation);
    }

    /// <summary>Reads new output or reconnects to the existing session without replaying input.</summary>
    /// <returns>The read request.</returns>
    internal Task ReadAsync()
    {
        if (CanReconnect && !_closed && !Detached)
        {
            _poll = CallAsync("read");
            Raise(nameof(CanSubmit));
        }

        return _poll;
    }

    /// <summary>Sends the edited command with a terminal carriage return.</summary>
    /// <returns>The input request.</returns>
    internal async Task SendAsync()
    {
        var command = Input;
        var sequence = _sequence;
        var session = _sessionId;
        if (!CanSubmit || command.Length == 0)
        {
            return;
        }

        await _poll;
        if (!CanSend || Input != command || session != _sessionId || sequence != _sequence)
        {
            return;
        }

        _pendingCommand = Input;
        _pendingSequence = _sequence;
        var input = Input.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
        await CallAsync("send", $"{input}\r");
    }

    /// <summary>Sends a terminal interrupt after an explicit click.</summary>
    /// <returns>The input request.</returns>
    internal async Task InterruptAsync()
    {
        if (CanSend)
        {
            await CallAsync("send", "\u0003");
        }
    }

    /// <summary>Applies the edited dimensions to the live session.</summary>
    /// <returns>The resize request.</returns>
    internal async Task ResizeAsync()
    {
        if (CanSend)
        {
            await CallAsync("resize");
        }
    }

    /// <summary>Closes the process explicitly or when the owning window closes.</summary>
    /// <returns>The close request.</returns>
    internal async Task CloseAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ClosePollMilliseconds));
        while (Volatile.Read(ref _busy) != 0)
        {
            _ = await timer.WaitForNextTickAsync();
        }

        if (_attempted)
        {
            await CallAsync(CloseOperation);
        }
    }

    /// <summary>Adds only the output selected by the user to the prompt draft.</summary>
    /// <param name="text">The selected output.</param>
    internal void UseOutput(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (DraftAvailable?.Invoke() == false)
        {
            Status = "Select the original project in the Master before adding output.";
            return;
        }

        draft($"Terminal output from {folder}:\n{text}");
    }

    /// <summary>Parses one bounded dimension with a safe fallback for unrelated operations.</summary>
    /// <param name="text">The edited value.</param>
    /// <param name="minimum">The minimum.</param>
    /// <param name="maximum">The maximum.</param>
    /// <param name="fallback">The fallback.</param>
    /// <returns>The dimension and validation result.</returns>
    private static (int Value, bool Invalid) Dimension(string text, int minimum, int maximum, int fallback)
    {
        var valid = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum;
        return (valid ? value : fallback, !valid);
    }

    /// <summary>Performs a bounded call and preserves input across connection failures.</summary>
    /// <param name="operation">The terminal operation.</param>
    /// <param name="input">Raw terminal input.</param>
    /// <returns>Whether the host acknowledged the operation.</returns>
    private async Task<bool> CallAsync(string operation, string input = "")
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return false;
        }

        NotifyActions();
        try
        {
            var request = Request(operation, input);
            if (request is null)
            {
                return false;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            var reply = await HostCalls.TerminalAsync(link, request, timeout.Token);
            return Apply(reply, operation);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = $"Connection interrupted: {exception.Message}. Reconnect reads the same session; commands are never replayed automatically.";
            return false;
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
            NotifyActions();
        }
    }

    /// <summary>Validates dimensions only when they affect the requested operation.</summary>
    /// <param name="operation">The operation.</param>
    /// <param name="input">Raw input.</param>
    /// <returns>The request, or null for invalid dimensions.</returns>
    private TerminalRequest? Request(string operation, string input)
    {
        var columns = Dimension(Columns, MinimumColumns, MaximumColumns, DefaultColumns);
        var rows = Dimension(Rows, MinimumRows, DefaultColumns, DefaultRows);
        if (operation is CreateOperation or "resize" && (columns.Invalid || rows.Invalid))
        {
            Status = "Use 20–300 columns and 5–100 rows.";
            return null;
        }

        _attempted |= operation == CreateOperation;
        var launch = operation == CreateOperation && IsProgram;
        var verb = operation;
        if (launch)
        {
            verb = LaunchVerb;
        }

        return new(verb)
        {
            SessionId = _sessionId,
            Folder = folder,
            Shell = Shell,
            Input = input,
            Cursor = _cursor,
            Sequence = _sequence,
            Columns = columns.Value,
            Rows = rows.Value,
            Profile = launch ? Profile : null,
            TaskId = launch ? TaskId : Guid.Empty,
            NativeSession = launch ? NativeSession : string.Empty,
        };
    }

    /// <summary>Consumes one acknowledgement and reconciles uncertain input.</summary>
    /// <param name="reply">The host acknowledgement.</param>
    /// <param name="operation">The completed operation.</param>
    /// <returns>Whether it succeeded.</returns>
    private bool Apply(TerminalReply reply, string operation)
    {
        _closed |= reply.Closed;
        if (reply.Error.Length > 0)
        {
            if (operation == CreateOperation)
            {
                // A definitive rejection owns no shell. Polling it would hide the actual error.
                _attempted = false;
                _closed = true;
            }

            Status = reply.Error;
            return false;
        }

        _started = true;
        _closed = reply.Closed || operation == CloseOperation;
        _attempted = operation != CloseOperation;
        _cursor = reply.Cursor;
        ReconcileInput(reply.NextSequence);
        _sequence = Math.Max(1, reply.NextSequence);
        var prefix = reply.Truncated ? "\n[Older host output was truncated]\n" : string.Empty;
        var combined = $"{Output}{prefix}{_text.Append(reply.Output)}";
        Output = combined.Length > OutputLimit ? $"[Older local scrollback was trimmed]\n{combined[^RetainedOutput..]}" : combined;
        if (IsProgram)
        {
            Status = _closed ? "Program stopped." : "Connected to the program.";
            return true;
        }

        Status = _closed ? "Session closed. Start opens a new session." : "Connected. Select output to add it to the prompt draft.";
        return true;
    }

    /// <summary>Clears a command only when the host sequence proves it was accepted.</summary>
    /// <param name="next">The next accepted input sequence.</param>
    private void ReconcileInput(long next)
    {
        if (_pendingCommand is not { } command)
        {
            return;
        }

        if (next > _pendingSequence && Input == command)
        {
            Input = string.Empty;
        }

        _pendingCommand = null;
    }

    /// <summary>Updates capability bindings after a connection change.</summary>
    private void NotifyActions()
    {
        Raise(nameof(CanStart));
        Raise(nameof(CanSend));
        Raise(nameof(CanSubmit));
        Raise(nameof(CanReconnect));
    }
}
