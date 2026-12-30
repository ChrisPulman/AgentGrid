// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Runs;
using Porta.Pty;

namespace AgentGrid.Engine.Terminals;

/// <summary>Authorizes and leases interactive shells for this node.</summary>
internal sealed class TerminalService : IAsyncDisposable
{
    /// <summary>The native handoff operation.</summary>
    private const string ResumeOperation = "resume";

    /// <summary>The node owner's private storage.</summary>
    private readonly string _folder;

    /// <summary>Shares native session ownership with the run scheduler.</summary>
    private readonly SessionLeases _leases;

    /// <summary>Resolves verified native chat sessions.</summary>
    private readonly CliHandoff? _handoff;

    /// <summary>Serializes session changes across links.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Live shells and recently exited scrollback.</summary>
    private readonly Dictionary<Guid, TerminalSession> _sessions = [];

    /// <summary>Rejects late creation retries after close.</summary>
    private readonly Queue<(string Master, Guid Id)> _retired = [];

    /// <summary>Checks for idle sessions and revoked grants.</summary>
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(5));

    /// <summary>Background expiry worker.</summary>
    private readonly Task _expiry;

    /// <summary>Initializes a new instance of the <see cref="TerminalService"/> class.</summary>
    /// <param name="folder">Node storage.</param>
    /// <param name="leases">Native provider ownership.</param>
    /// <param name="handoff">Original chat resolver.</param>
    internal TerminalService(string folder, SessionLeases? leases = null, CliHandoff? handoff = null)
    {
        _folder = folder;
        _leases = leases ?? new();
        _handoff = handoff;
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
            if (request.Operation == "discover")
            {
                return Allowed(master, request.Folder)
                    ? new()
                    {
                        Programs = CliLaunch.Discover(),
                        Shells = Array.FindAll(TerminalRequest.ShellChoices(ExecutionPlatform.Current), shell => Options(request with { Shell = shell }) is not null),
                    }
                    : Denied();
            }

            return await ExecuteLockedAsync(master, request, token).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            return new() { Error = error.Message };
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Reports missing terminal consent.</summary>
    /// <returns>The refusal.</returns>
    private static TerminalReply Denied() => new()
    {
        Error = "The node owner must allow this Master and project folder before starting a terminal. "
            + "On the node, run agentgrid-node terminal allow --directory \"<project path>\" (add --master \"<paired name>\" for a remote Master).",
    };

    /// <summary>Releases native session ownership on exit.</summary>
    /// <param name="request">Client action.</param>
    /// <param name="reply">Latest session state.</param>
    /// <param name="session">Running terminal.</param>
    /// <returns>Whether to dispose the terminal.</returns>
    private static bool ShouldClose(TerminalRequest request, TerminalReply reply, TerminalSession session) =>
        request.Operation == "close" || (reply.Closed && session.Scope.Operation != "create");

    /// <summary>Resolves a fixed platform shell and disables startup profiles where available.</summary>
    /// <param name="request">Initial shell and dimensions.</param>
    /// <returns>PTY options or null for unsupported shell choices.</returns>
    private static PtyOptions? Options(TerminalRequest request)
    {
        var options = new PtyOptions { Name = "xterm-256color", Cwd = request.Folder, Cols = request.Columns, Rows = request.Rows };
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

        return CliLaunch.IsExecutable(options.App) ? options : null;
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
            if (!CanCreate(master, request))
            {
                return new() { Error = "Terminal unavailable. Start a new session.", Closed = true };
            }

            if (!Allowed(master, request.Folder))
            {
                return Denied();
            }

            session = await StartAsync(master, request, token).ConfigureAwait(false);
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
        if (ShouldClose(request, reply, session))
        {
            await CloseAsync(session).ConfigureAwait(false);
        }

        return reply;
    }

    /// <summary>Records early cancellations and checks a missing session for a late retry.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="request">Operation for an unknown session.</param>
    /// <returns>Whether creation may proceed to the consent check.</returns>
    private bool CanCreate(string master, TerminalRequest request)
    {
        // A close can arrive before a delayed start on another connection.
        if (request.Operation == "close" && Allowed(master, request.Folder))
        {
            Retire(master, request.SessionId);
        }

        return request.Operation is "create" or "launch" or ResumeOperation && !_retired.Contains((master, request.SessionId));
    }

    /// <summary>Creates one approved program without replaying terminal input.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="request">Pinned program and checkout.</param>
    /// <param name="token">Stops creation.</param>
    /// <returns>The new terminal.</returns>
    /// <exception cref="InvalidOperationException">The program or session is unavailable.</exception>
    private async Task<TerminalSession> StartAsync(string master, TerminalRequest request, CancellationToken token)
    {
        const int maximum = 8;
        if (_sessions.Count >= maximum)
        {
            throw new InvalidOperationException("Close another session. Each node accepts eight terminals.");
        }

        var options = request.Operation switch
        {
            "create" => Options(request),
            "launch" when request.Profile is { } profile => CliLaunch.Options(profile, request),
            ResumeOperation => _handoff?.Resolve(master, request),
            _ => null,
        } ?? throw new InvalidOperationException("Choose an installed shell or supported program.");
        var lease = request.Operation == ResumeOperation
            ? _leases.TryAcquire(request.NativeSession) ?? throw new InvalidOperationException("This provider session is already in use. Finish the other turn first.")
            : null;
        try
        {
            // A background node can inherit TERM=dumb even though this child has a PTY.
            options.Environment ??= new Dictionary<string, string>(StringComparer.Ordinal);
            _ = options.Environment.TryAdd("TERM", options.Name ?? "xterm");
            options.UseAsyncIo = OperatingSystem.IsWindows();
            _ = options.Environment.TryAdd("COLORTERM", "truecolor");
            var pty = await PtyProvider.SpawnAsync(options, token).ConfigureAwait(false);
            return new(pty, master, request with { Input = string.Empty }, lease);
        }
        catch
        {
            lease?.Dispose();
            throw;
        }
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
        Retire(session.Master, session.Scope.SessionId);
        await session.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Prevents a retry from reopening a closed terminal for its authenticated owner.</summary>
    /// <param name="master">The authenticated Master credential hash.</param>
    /// <param name="id">The session cancelled or closed by that Master.</param>
    private void Retire(string master, Guid id)
    {
        if (_retired.Contains((master, id)))
        {
            return;
        }

        _retired.Enqueue((master, id));
        if (_retired.Count > 1024)
        {
            _ = _retired.Dequeue();
        }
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
