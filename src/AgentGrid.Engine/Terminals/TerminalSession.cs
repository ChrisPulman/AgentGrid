// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Threading.Channels;
using AgentGrid.Core.Wire;
using Porta.Pty;

namespace AgentGrid.Engine.Terminals;

/// <summary>Owns one PTY and keeps a bounded, cursor-addressed output window.</summary>
internal sealed class TerminalSession : IAsyncDisposable
{
    /// <summary>Maximum retained UTF-16 units.</summary>
    private const int Capacity = 65_536;

    /// <summary>Maximum UTF-8 bytes per send.</summary>
    private const int MaxInput = 16 * 1024;

    /// <summary>Read buffer length.</summary>
    private const int Chunk = 4096;

    /// <summary>Shell connection.</summary>
    private readonly IPtyConnection _pty;

    /// <summary>Stops outstanding I/O before Windows releases its native handles.</summary>
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Tracks the input and output pumps through shutdown.</summary>
    private readonly Task _pumps;

    /// <summary>Held until a native handoff process stops.</summary>
    private readonly IDisposable? _lease;

    /// <summary>Limits pending input even when the shell stops reading.</summary>
    private readonly Channel<string> _input = Channel.CreateBounded<string>(4);

    /// <summary>Serializes output updates and reads.</summary>
    private readonly Lock _gate = new();

    /// <summary>Recent shell output.</summary>
    private readonly StringBuilder _output = new();

    /// <summary>Absolute output position.</summary>
    private long _cursor;

    /// <summary>Next acceptable input number.</summary>
    private long _next = 1;

    /// <summary>Detects conflicting retries.</summary>
    private string _previous = string.Empty;

    /// <summary>Whether output has ended.</summary>
    private volatile bool _closed;

    /// <summary>Initializes a new instance of the <see cref="TerminalSession"/> class.</summary>
    /// <param name="pty">The connected shell.</param>
    /// <param name="master">The owning credential.</param>
    /// <param name="request">The original scope.</param>
    /// <param name="lease">Exclusive native session when applicable.</param>
    internal TerminalSession(IPtyConnection pty, string master, TerminalRequest request, IDisposable? lease = null)
    {
        _pty = pty;
        _lease = lease;
        Master = master;
        Scope = request;
        _pumps = Task.WhenAll(Task.Run(ReadAsync), Task.Run(WriteAsync));
    }

    /// <summary>Gets the owning credential.</summary>
    internal string Master { get; }

    /// <summary>Gets the starting folder and shell.</summary>
    internal TerminalRequest Scope { get; }

    /// <summary>Gets the last client activity.</summary>
    internal long LastUse { get; private set; } = Environment.TickCount64;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _ = _input.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            if (!_pty.WaitForExit(0))
            {
                await _pty.KillAsync().ConfigureAwait(false);
                if (OperatingSystem.IsWindows())
                {
                    // KillAsync requests job termination. Wait for Windows to release the shell's working directory.
                    _ = await Task.Run(() => _pty.WaitForExit(Timeout.Infinite)).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            try
            {
                await DrainAsync().ConfigureAwait(false);
            }
            finally
            {
                _stopping.Dispose();
                _lease?.Dispose();
            }
        }
    }

    /// <summary>Applies a serialized operation and snapshots available output.</summary>
    /// <param name="request">The client operation.</param>
    /// <returns>Session status with incremental output.</returns>
    internal TerminalReply Apply(TerminalRequest request)
    {
        LastUse = Environment.TickCount64;
        if (request.Operation == "resize" && !_closed)
        {
            return Resize(request);
        }

        var error = request.Operation switch
        {
            "create" or "launch" or "resume" when !SameProgram(request) => "This terminal ID already has a different scope.",
            "create" or "launch" or "resume" or "read" or "close" => string.Empty,
            _ when _closed => "The shell has exited.",
            "send" => Send(request),
            _ => "Unknown terminal operation.",
        };

        return Snapshot(request, error);
    }

    /// <summary>Captures pending output before the PTY emits a redraw at the new dimensions.</summary>
    /// <param name="request">Validated dimensions.</param>
    /// <returns>The output at the original size. The next read includes the redraw.</returns>
    private TerminalReply Resize(TerminalRequest request)
    {
        var pending = Snapshot(request, string.Empty);
        if (!pending.Closed)
        {
            _pty.Resize(request.Columns, request.Rows);
        }

        return pending;
    }

    /// <summary>Captures pending output and its cursor together.</summary>
    /// <param name="request">The client operation.</param>
    /// <param name="error">Any operation error.</param>
    /// <returns>The atomic snapshot.</returns>
    private TerminalReply Snapshot(TerminalRequest request, string error)
    {
        lock (_gate)
        {
            var start = _cursor - _output.Length;
            var offset = (int)(Math.Clamp(request.Cursor, start, _cursor) - start);
            return new()
            {
                SessionId = Scope.SessionId,
                Error = error,
                Closed = _closed || request.Operation == "close",
                Cursor = _cursor,
                NextSequence = _next,
                Truncated = request.Cursor < start,
                Output = _output.ToString(offset, _output.Length - offset),
            };
        }
    }

    /// <summary>Accepts creation retries only for the original scope.</summary>
    /// <param name="request">Request being reconciled.</param>
    /// <returns>Whether it matches the pinned session.</returns>
    private bool SameProgram(TerminalRequest request)
    {
        if (request.Operation != Scope.Operation || request.Folder != Scope.Folder || request.Shell != Scope.Shell
            || request.NativeSession != Scope.NativeSession || request.TaskId != Scope.TaskId)
        {
            return false;
        }

        return request.Profile is { } profile
            ? Scope.Profile is { } original && profile.Name == original.Name && profile.Executable == original.Executable
                && profile.Arguments.AsSpan().SequenceEqual(original.Arguments)
            : Scope.Profile is null;
    }

    /// <summary>Accepts each input sequence at most once.</summary>
    /// <param name="request">The input.</param>
    /// <returns>An error or an empty string.</returns>
    private string Send(TerminalRequest request)
    {
        if (request.Input is not { Length: > 0 and <= MaxInput } || Encoding.UTF8.GetByteCount(request.Input) > MaxInput)
        {
            return "Send between 1 byte and 16 KiB of UTF-8 input.";
        }

        if (request.Sequence != _next)
        {
            return request.Sequence == _next - 1 && request.Input == _previous ? string.Empty : "Read the terminal to check the next input sequence.";
        }

        if (!_input.Writer.TryWrite(request.Input))
        {
            return "The terminal cannot accept input right now.";
        }

        _previous = request.Input;
        _next++;
        return string.Empty;
    }

    /// <summary>Allows in-flight reads to end before their native handles can be reused.</summary>
    /// <returns>Completion of both pumps and native cleanup.</returns>
    private async Task DrainAsync()
    {
        // A descendant can retain a Unix slave after shell termination. Close the master
        // to unblock that read only if cancellation and shell exit did not drain it.
        const int graceMilliseconds = 1000;
        var released = false;
        try
        {
            if (!OperatingSystem.IsWindows() && !_pumps.IsCompleted)
            {
                var grace = Task.Delay(graceMilliseconds);
                if (await Task.WhenAny(_pumps, grace).ConfigureAwait(false) == grace)
                {
                    released = true;
                    _pty.Dispose();
                }
            }

            await _pumps.ConfigureAwait(false);
        }
        finally
        {
            if (!released)
            {
                _pty.Dispose();
            }
        }
    }

    /// <summary>Writes independently of host calls to avoid blocking other sessions.</summary>
    /// <returns>The asynchronous pump.</returns>
    private async Task WriteAsync()
    {
        try
        {
            await foreach (var text in _input.Reader.ReadAllAsync(_stopping.Token).ConfigureAwait(false))
            {
                await _pty.WriterStream.WriteAsync(Encoding.UTF8.GetBytes(text), _stopping.Token).ConfigureAwait(false);
                await _pty.WriterStream.FlushAsync(_stopping.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Normal terminal shutdown.
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _closed = true;
        }
    }

    /// <summary>Decodes UTF-8 across read boundaries until shell exit.</summary>
    /// <returns>The asynchronous pump.</returns>
    private async Task ReadAsync()
    {
        try
        {
            using var reader = new StreamReader(_pty.ReaderStream, Encoding.UTF8, false, Chunk, true);
            var buffer = new char[Chunk];
            while (await reader.ReadAsync(buffer.AsMemory(), _stopping.Token).ConfigureAwait(false) is var count && count > 0)
            {
                lock (_gate)
                {
                    _ = _output.Append(buffer, 0, count);
                    _cursor += count;
                    if (_output.Length > Capacity)
                    {
                        _ = _output.Remove(0, _output.Length - Capacity);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Normal terminal shutdown.
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // Unix PTYs can report EIO when the slave exits.
        }
        finally
        {
            _closed = true;
            _ = _input.Writer.TryComplete();
        }
    }
}
