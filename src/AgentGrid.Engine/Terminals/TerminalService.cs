// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Wire;
using Porta.Pty;

namespace AgentGrid.Engine.Terminals;

/// <summary>Authorizes and leases interactive shells for this node.</summary>
internal sealed class TerminalService : IAsyncDisposable
{
    /// <summary>The node owner's private storage.</summary>
    private readonly string _folder;

    /// <summary>Serializes session changes across links.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Live shells and recently exited scrollback.</summary>
    private readonly Dictionary<Guid, TerminalSession> _sessions = [];

    /// <summary>Rejects late creation retries after close.</summary>
    private readonly Queue<Guid> _retired = [];

    /// <summary>Checks for idle sessions and revoked grants.</summary>
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(5));

    /// <summary>Background expiry worker.</summary>
    private readonly Task _expiry;

    /// <summary>Initializes a new instance of the <see cref="TerminalService"/> class.</summary>
    /// <param name="folder">Node storage.</param>
    internal TerminalService(string folder)
    {
        _folder = folder;
        _expiry = ExpireAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _timer.Dispose();
        await _expiry.ConfigureAwait(false);
        foreach (var session in _sessions.Values)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        _gate.Dispose();
    }

    /// <summary>Executes one operation under the authenticated Master identity.</summary>
    /// <param name="master">Credential hash.</param>
    /// <param name="request">The operation.</param>
    /// <param name="token">Stops waiting.</param>
    /// <returns>The latest terminal state.</returns>
    internal async Task<TerminalReply> ExecuteAsync(string master, TerminalRequest request, CancellationToken token)
    {
        const int minCols = 20;
        const int maxCols = 300;
        const int minRows = 5;
        const int maxRows = 100;
        if (request.SessionId == Guid.Empty || request.Columns is < minCols or > maxCols || request.Rows is < minRows or > maxRows || request.Cursor < 0)
        {
            return new() { Error = "Use a session ID, nonnegative cursor and dimensions of 20–300 columns by 5–100 rows." };
        }

        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ExecuteLockedAsync(master, request, token).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Resolves a fixed platform shell and disables startup profiles where available.</summary>
    /// <param name="request">Initial shell and dimensions.</param>
    /// <returns>PTY options or null for unsupported shell choices.</returns>
    private static PtyOptions? Options(TerminalRequest request)
    {
        var options = new PtyOptions { Name = "xterm", Cwd = request.Folder, Cols = request.Columns, Rows = request.Rows };
        if (OperatingSystem.IsWindows())
        {
            switch (request.Shell)
            {
                case "default" or "cmd":
                    {
                        options.App = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                        options.CommandLine = ["/d"];
                        break;
                    }

                case "powershell":
                    {
                        options.App = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                        options.CommandLine = ["-NoLogo", "-NoProfile"];
                        break;
                    }

                default:
                    return null;
            }
        }
        else
        {
            options.App = request.Shell switch
            {
                "default" or "sh" => "/bin/sh",
                "bash" => "/bin/bash",
                "zsh" => "/bin/zsh",
                _ => string.Empty,
            };
        }

        return File.Exists(options.App) ? options : null;
    }

    /// <summary>Finds an owned session or creates one under an exact grant.</summary>
    /// <param name="master">Credential hash.</param>
    /// <param name="request">The operation.</param>
    /// <param name="token">Stops shell creation.</param>
    /// <returns>Current state.</returns>
    private async Task<TerminalReply> ExecuteLockedAsync(string master, TerminalRequest request, CancellationToken token)
    {
        var id = request.SessionId;
        var session = _sessions.GetValueOrDefault(id);
        if (session is null)
        {
            if (request.Operation != "create" || _retired.Contains(id))
            {
                return new() { Error = "Terminal unavailable. Start a new session.", Closed = true };
            }

            if (!Allowed(master, request.Folder))
            {
                return new() { Error = "The node owner must allow this Master and project folder before starting a terminal." };
            }

            if (_sessions.Count >= 8 || Options(request) is not { } options)
            {
                return new() { Error = "Choose an installed shell or close another session. Each node accepts eight terminals." };
            }

            options.UseAsyncIo = OperatingSystem.IsWindows();
            var pty = await PtyProvider.SpawnAsync(options, token).ConfigureAwait(false);
            session = new(pty, master, request with { Input = string.Empty });
            _sessions[id] = session;
        }

        if (session.Master != master)
        {
            return new() { Error = "Terminal unavailable. Start a new session.", Closed = true };
        }

        if (!Allowed(master, session.Scope.Folder))
        {
            await CloseAsync(session).ConfigureAwait(false);
            return new() { Error = "Terminal access was revoked.", Closed = true };
        }

        var reply = session.Apply(request);
        if (request.Operation == "close")
        {
            await CloseAsync(session).ConfigureAwait(false);
        }

        return reply;
    }

    /// <summary>Checks both current authority and local owner consent.</summary>
    /// <param name="master">Credential hash.</param>
    /// <param name="folder">Initial working directory.</param>
    /// <returns>Whether access remains authorized.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Allowed(string master, string folder) => TerminalConsent.Allows(_folder, folder, master);

    /// <summary>Releases the PTY and remembers the most recent closed IDs.</summary>
    /// <param name="session">The owned session.</param>
    /// <returns>Completion of both terminal pumps.</returns>
    private async Task CloseAsync(TerminalSession session)
    {
        _ = _sessions.Remove(session.Scope.SessionId);
        _retired.Enqueue(session.Scope.SessionId);
        if (_retired.Count > 1024)
        {
            _ = _retired.Dequeue();
        }

        await session.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Reaps disconnected shells after fifteen minutes without client activity.</summary>
    /// <returns>The expiry loop.</returns>
    private async Task ExpireAsync()
    {
        const int idleMilliseconds = 900_000;
        while (await _timer.WaitForNextTickAsync().ConfigureAwait(false))
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var session in _sessions.Values)
                {
                    if (Environment.TickCount64 - session.LastUse >= idleMilliseconds || !Allowed(session.Master, session.Scope.Folder))
                    {
                        await CloseAsync(session).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                _ = _gate.Release();
            }
        }
    }
}
