// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Tracks bounded output and ordered input for one remote shell.</summary>
/// <param name="link">The pinned host connection.</param>
/// <param name="folder">The exact project folder.</param>
/// <param name="draft">Adds selected output to the draft without submitting it.</param>
internal sealed partial class TerminalPaneViewModel(NodeLink link, string folder, Action<string> draft) : ViewModel
{
    /// <summary>The standard shell on the node.</summary>
    private const string DefaultShell = "default";

    /// <summary>A user action owns the connection and temporarily blocks other actions.</summary>
    private const int Acting = 1;

    /// <summary>An output read owns the connection without disabling the controls.</summary>
    private const int Polling = 2;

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

    /// <summary>Direct executable profiles offered by this pane's pinned node.</summary>
    private readonly Dictionary<string, CliProfile> _programs = [with(StringComparer.Ordinal)];

    /// <summary>Whether a discovery request is running.</summary>
    private bool _discovering;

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

    /// <summary>Gets shell names and available provider CLIs on the selected node.</summary>
    public ObservableCollection<string> Shells { get; } = [DefaultShell, .. TerminalRequest.ShellChoices(link.Platform)];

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
    public string Shell
    {
        get;
        set
        {
            if (!CanChoose || string.IsNullOrEmpty(value) || !Shells.Contains(value) || !Set(ref field, value))
            {
                return;
            }

            Profile = _programs.GetValueOrDefault(value);
            Status = LaunchHint;
            Raise(nameof(ShowQuickCommands));
            Raise(nameof(LaunchHint));
        }
    } = DefaultShell;

    /// <summary>Gets whether the launch target can change without an uncertain start.</summary>
    public bool CanChoose => CanStart && !Attached;

    /// <summary>Gets whether Git and build commands are appropriate for this shell.</summary>
    public bool ShowQuickCommands => !IsProgram && Profile is null;

    /// <summary>Gets the executable selected for the next launch.</summary>
    public string LaunchHint => Profile?.Executable ?? "Choose a shell or an installed agent CLI, then Start.";

    /// <summary>Gets or sets the command text; changing it does not execute it.</summary>
    public string Input { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets requested columns.</summary>
    public string Columns { get; set => Set(ref field, value); } = "100";

    /// <summary>Gets or sets requested rows.</summary>
    public string Rows { get; set => Set(ref field, value); } = "24";

    /// <summary>Gets the bounded plain-text scrollback.</summary>
    public string Output { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the current session state or actionable connection failure.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Choose a shell or agent CLI, then Start. Commands run only when you send them.";

    /// <summary>Gets a value indicating whether the session may be started.</summary>
    public bool CanStart => Volatile.Read(ref _busy) != Acting && (!_started || _closed);

    /// <summary>Gets a value indicating whether the running session accepts actions.</summary>
    public bool CanSend => Volatile.Read(ref _busy) != Acting && !Detached && _started && !_closed && _pendingCommand is null;

    /// <summary>Gets whether Send can run immediately or after the current read.</summary>
    public bool CanSubmit => CanSend;

    /// <summary>Gets a value indicating whether a read can reconnect to the same session.</summary>
    public bool CanReconnect => Volatile.Read(ref _busy) != Acting && Attached;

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

    /// <summary>Gets the shell identifier used on the wire.</summary>
    private string ShellIdentifier => Profile is null ? Shell : DefaultShell;

    /// <summary>Gets whether this selection is a program launch or resume.</summary>
    private bool LaunchProgram => IsProgram || Profile is not null;

    /// <summary>Gets the specialized start operation.</summary>
    private string LaunchVerb => Profile is null ? "resume" : "launch";

    /// <summary>Lists authorized programs on the project host without executing them.</summary>
    /// <returns>The discovery request.</returns>
    internal async Task DiscoverAsync()
    {
        if (IsProgram || !CanChoose || _discovering)
        {
            return;
        }

        _discovering = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            var id = new Guid(RandomNumberGenerator.GetBytes(IdentifierBytes));
            var reply = await HostCalls.TerminalAsync(link, new("discover") { SessionId = id, Folder = folder }, timeout.Token);
            if (!CanChoose)
            {
                return;
            }

            if (reply.Error.Length > 0)
            {
                AddPrograms([]);
                Status = reply.Error;
                return;
            }

            RefreshShells(reply.Shells);
            AddPrograms(reply.Programs);
            if (!_attempted && !_closed)
            {
                Status = LaunchHint;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CanChoose)
            {
                Status = $"Could not list agent CLIs. Reopen the list to retry. {error.Message}";
            }
        }
        finally
        {
            _discovering = false;
        }
    }

    /// <summary>Adds direct CLI profiles without changing the user's current selection.</summary>
    /// <param name="programs">Programs discovered by the selected node.</param>
    internal void AddPrograms(CliProfile[] programs)
    {
        RemoveUnavailable(programs);
        foreach (var program in programs)
        {
            var label = program.Name switch
            {
                "claude" => "Claude CLI",
                "codex" => "Codex CLI",
                "copilot" => "GitHub Copilot CLI",
                "agy" => "Antigravity CLI",
                "opencode" => "OpenCode CLI",
                "kiro-cli" => "Kiro CLI",
                "cursor-agent" => "Cursor Agent CLI",
                "gemini" => "Gemini CLI",
                "grok" => "Grok CLI",
                "hermes" => "Hermes CLI",
                "pi" => "Pi CLI",
                "muse" => "Muse CLI",
                _ => $"{program.Name} CLI",
            };
            if (program.Arguments.Length == 0 && _programs.TryAdd(label, program))
            {
                Shells.Add(label);
            }
        }
    }

    /// <summary>Sends a single control key to the active program.</summary>
    /// <param name="key">Terminal key sequence.</param>
    /// <returns>The input operation.</returns>
    internal async Task KeyAsync(string key)
    {
        if (key.Length > 0)
        {
            await ControlAsync("send", key);
        }
    }

    /// <summary>Starts the selected shell after explicit user action.</summary>
    /// <returns>The creation request.</returns>
    internal async Task StartAsync()
    {
        var session = _sessionId;
        await _direct;
        await _poll;
        if (!CanStart || session != _sessionId)
        {
            return;
        }

        if (_closed)
        {
            // An exited shell retains its final scrollback on the host until explicitly closed.
            if (_attempted)
            {
                await CloseAsync();
            }

            if (_attempted || Detached)
            {
                return;
            }

            _sessionId = new(RandomNumberGenerator.GetBytes(IdentifierBytes));
            _cursor = 0;
            _sequence = 1;
            _closed = false;
            _started = false;
            _attempted = false;
            _pendingCommand = null;
            Output = string.Empty;
            _screenFailed = false;
            _text.Reset();
        }

        await CallAsync(CreateOperation);
    }

    /// <summary>Reads new output or reconnects to the existing session without replaying input.</summary>
    /// <returns>The read request.</returns>
    internal Task ReadAsync()
    {
        if (CanReconnect && !Detached && _poll.IsCompleted && _direct.IsCompleted)
        {
            _poll = CallAsync("read");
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

        await _direct;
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InterruptAsync() => KeyAsync("\u0003");

    /// <summary>Applies the edited dimensions to the live session.</summary>
    /// <returns>The resize request.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ResizeAsync() => ControlAsync("resize", string.Empty);

    /// <summary>Closes the process explicitly or when the owning window closes.</summary>
    /// <returns>The close request.</returns>
    internal async Task CloseAsync()
    {
        _generation++;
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

    /// <summary>Reconciles known shell IDs while preserving installed CLI selections.</summary>
    /// <param name="installed">The host's discovery result, absent on older nodes.</param>
    internal void RefreshShells(string[]? installed)
    {
        var position = 1;
        installed ??= TerminalRequest.ShellChoices(link.Platform);
        foreach (var shell in TerminalRequest.KnownShells)
        {
            if (Array.IndexOf(installed, shell) >= 0)
            {
                if (!Shells.Contains(shell))
                {
                    Shells.Insert(position, shell);
                }

                position++;
            }
            else
            {
                if (Shell == shell)
                {
                    Shell = DefaultShell;
                }

                _ = Shells.Remove(shell);
            }
        }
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

    /// <summary>Removes obsolete entries without silently switching a selected executable.</summary>
    /// <param name="programs">Current executable profiles on this host.</param>
    private void RemoveUnavailable(CliProfile[] programs)
    {
        for (var index = Shells.Count - 1; index >= 0; index--)
        {
            var label = Shells[index];
            if (!_programs.TryGetValue(label, out var previous)
                || Array.Exists(programs, item => item.Name == previous.Name && item.Executable == previous.Executable && item.Arguments.Length == 0))
            {
                continue;
            }

            if (Shell == label)
            {
                Shell = DefaultShell;
            }

            _ = _programs.Remove(label);
            Shells.RemoveAt(index);
        }
    }

    /// <summary>Waits for an outstanding read and checks that the intended session is still active.</summary>
    /// <param name="operation">The terminal action.</param>
    /// <param name="input">The key sequence, if any.</param>
    /// <returns>The action completion.</returns>
    private async Task ControlAsync(string operation, string input)
    {
        var session = _sessionId;
        if (!CanSend)
        {
            return;
        }

        await _direct;
        await _poll;
        if (CanSend && session == _sessionId)
        {
            await CallAsync(operation, input);
        }
    }

    /// <summary>Performs a bounded call and preserves input across connection failures.</summary>
    /// <param name="operation">The terminal operation.</param>
    /// <param name="input">Raw terminal input.</param>
    /// <param name="direct">Whether the action belongs to the live input stream.</param>
    /// <returns>Whether the host acknowledged the operation.</returns>
    private async Task<bool> CallAsync(string operation, string input = "", bool direct = false)
    {
        var polling = direct || operation == "read";
        var before = (CanStart, CanChoose, CanSend, CanReconnect);
        if (Interlocked.CompareExchange(ref _busy, polling ? Polling : Acting, 0) != 0)
        {
            return false;
        }

        if (!polling)
        {
            NotifyActions();
        }

        try
        {
            var request = Request(operation, input);
            if (request is null)
            {
                return false;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            var reply = await HostCalls.TerminalAsync(link, request, timeout.Token);
            var success = Apply(reply, operation);
            UpdateScreen(reply, request);
            return success;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StopDirectInput();
            Status = $"Connection interrupted: {exception.Message}. Reconnect reads the same session; commands are never replayed automatically.";
            return false;
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
            if (!polling || before != (CanStart, CanChoose, CanSend, CanReconnect))
            {
                NotifyActions();
            }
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
        var launch = operation == CreateOperation && LaunchProgram;
        var verb = operation;
        if (launch)
        {
            verb = LaunchVerb;
        }

        return new(verb)
        {
            SessionId = _sessionId,
            Folder = folder,
            Shell = ShellIdentifier,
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
            if (operation == CreateOperation || reply.Closed)
            {
                // A definitive rejection or retired session cannot be reconnected.
                _attempted = false;
                _closed = true;
            }

            Status = reply.Error;
            return false;
        }

        _started = true;
        _closed = reply.Closed || operation == CloseOperation;
        _attempted = operation != CloseOperation && (!_closed || !LaunchProgram);
        _cursor = reply.Cursor;
        ReconcileInput(reply.NextSequence);
        _sequence = Math.Max(1, reply.NextSequence);
        var prefix = reply.Truncated ? "\n[Older host output was truncated]\n" : string.Empty;
        var combined = $"{Output}{prefix}{_text.Append(reply.Output)}";
        Output = combined.Length > OutputLimit ? $"[Older local scrollback was trimmed]\n{combined[^RetainedOutput..]}" : combined;
        Status = SessionStatus();
        return true;
    }

    /// <summary>Describes the last acknowledged session state.</summary>
    /// <returns>The status for this pane.</returns>
    private string SessionStatus() => (LaunchProgram, _closed) switch
    {
        (_, false) when _screenFailed => Status,
        (true, true) => "Program stopped.",
        (true, false) => "Connected to the program.",
        (false, true) => "Session closed. Start opens a new session.",
        _ => "Connected. Select output to add it to the prompt draft.",
    };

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
        Raise(nameof(CanChoose));
        Raise(nameof(CanSend));
        Raise(nameof(CanSubmit));
        Raise(nameof(CanReconnect));
    }
}
