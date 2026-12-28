// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;

namespace AgentGrid.Engine.Notebooks;

/// <summary>Authorizes, bounds and leases stateful kernels to exact owner-approved paired Masters.</summary>
internal sealed class NotebookService : IAsyncDisposable
{
    /// <summary>The largest number of live kernels on one node.</summary>
    private const int MaximumSessions = 4;

    /// <summary>The bounded lifetime history of retired identities, never reused.</summary>
    private const int MaximumRetired = 1024;

    /// <summary>The largest accepted cell source in UTF-16 units.</summary>
    private const int MaximumSource = 65_536;

    /// <summary>The largest accepted directory or interpreter path.</summary>
    private const int MaximumPath = 4096;

    /// <summary>The largest accepted kernel name.</summary>
    private const int MaximumKernel = 128;

    /// <summary>The period between grant and lease rechecks.</summary>
    private const int SweepSeconds = 5;

    /// <summary>The operation that interrupts and retires a complete kernel session.</summary>
    private const string CloseOperation = "close";

    /// <summary>The bytes in one memory-limit mebibyte.</summary>
    private const long Mebibyte = 1024 * 1024;

    /// <summary>The unavailable-session response, which does not disclose another owner's session.</summary>
    private const string Unavailable = "Notebook unavailable. Start a new session.";

    /// <summary>The maximum time a running cell may go without a known-run poll.</summary>
    private static readonly TimeSpan _runningLease = TimeSpan.FromSeconds(60);

    /// <summary>The maximum time an idle kernel may retain its session.</summary>
    private static readonly TimeSpan _idleLease = TimeSpan.FromMinutes(15);

    /// <summary>The owner-controlled node storage.</summary>
    private readonly string _folder;

    /// <summary>The current host permission and capacity limits.</summary>
    private readonly Func<NodeLimits> _limits;

    /// <summary>The host's current sampled resource use and other running agents.</summary>
    private readonly Func<NodeStatus> _status;

    /// <summary>The node clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Serializes ownership, session creation and close across links.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The currently owned sessions.</summary>
    private readonly Dictionary<Guid, NotebookSession> _sessions = [];

    /// <summary>The closed IDs; no retired ID can recreate a kernel on a delayed retry.</summary>
    private readonly HashSet<Guid> _retired = [];

    /// <summary>The periodic grant and lease recheck.</summary>
    private readonly PeriodicTimer _timer;

    /// <summary>The background lease worker.</summary>
    private readonly Task _expiry;

    /// <summary>Rejects calls during teardown and makes disposal idempotent.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="NotebookService"/> class.</summary>
    /// <param name="folder">The node owner's storage.</param>
    /// <param name="limits">Reads current host limits.</param>
    /// <param name="status">Reads current host resource use.</param>
    /// <param name="clock">The node clock.</param>
    internal NotebookService(string folder, Func<NodeLimits> limits, Func<NodeStatus> status, TimeProvider clock)
    {
        _folder = folder;
        _limits = limits;
        _status = status;
        _clock = clock;
        _timer = new(TimeSpan.FromSeconds(SweepSeconds), clock);
        _expiry = ExpireAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _timer.Dispose();
        await _expiry.ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var session in _sessions.Values)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            _sessions.Clear();
        }
        finally
        {
            _ = _gate.Release();
        }

        _gate.Dispose();
    }

    /// <summary>Runs or reads a session only for its authenticated paired Master.</summary>
    /// <param name="master">The authenticated credential hash.</param>
    /// <param name="request">The explicitly selected operation.</param>
    /// <param name="token">Stops waiting for the metadata lock, not an accepted cell.</param>
    /// <returns>The accepted execution or retained result.</returns>
    internal async Task<NotebookReply> ExecuteAsync(string master, NotebookRequest request, CancellationToken token)
    {
        if (!Valid(request))
        {
            return new() { Error = "Use bounded notebook fields, a session ID and a run ID for run or poll." };
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return new() { Error = Unavailable };
        }

        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ExecuteLockedAsync(master, request).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Bounds identifiers and all fields before authorization or retaining state.</summary>
    /// <param name="request">The untrusted request.</param>
    /// <returns>Whether the request fits the protocol.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Valid(NotebookRequest request) => request.SessionId != Guid.Empty
        && request.Operation is "run" or "poll" or CloseOperation
        && (request.Operation == CloseOperation || request.RunId != Guid.Empty)
        && ValidText(request);

    /// <summary>Rejects null or oversized source and path fields from untrusted JSON.</summary>
    /// <param name="request">The notebook request.</param>
    /// <returns>Whether every text field fits its limit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidText(NotebookRequest request) => request.Source is { Length: <= MaximumSource }
        && request.Folder is { Length: <= MaximumPath } && request.Interpreter is { Length: <= MaximumPath }
        && request.Kernel is { Length: <= MaximumKernel };

    /// <summary>Enforces current exact grants and permission limits on every operation.</summary>
    /// <param name="master">The paired owner credential.</param>
    /// <param name="folder">The immutable authorized working directory.</param>
    /// <returns>Whether arbitrary local code execution remains allowed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Allowed(string master, string folder) => _limits().MaxPermission == PermissionLevel.Full
        && TerminalConsent.Allows(_folder, folder, master);

    /// <summary>Checks node concurrency, CPU and free-memory limits before more code runs.</summary>
    /// <param name="creating">Whether a new kernel process would be created.</param>
    /// <returns>Whether there is currently capacity.</returns>
    private bool HasCapacity(bool creating)
    {
        var limits = _limits();
        var status = _status();
        var count = _sessions.Count + (creating ? 1 : 0);
        if (count > MaximumSessions || count + status.Running > limits.MaxAgents || status.CpuPercent >= limits.MaxCpuPercent)
        {
            return false;
        }

        var required = ((long)limits.ReserveMemoryMegabytes + ((long)limits.AgentMemoryMegabytes * count)) * Mebibyte;
        return status.TotalMemory == 0 || status.AvailableMemory >= required;
    }

    /// <summary>Finds only a caller-owned session or creates an explicitly approved one.</summary>
    /// <param name="master">The paired credential hash.</param>
    /// <param name="request">The validated request.</param>
    /// <returns>The current state.</returns>
    private async Task<NotebookReply> ExecuteLockedAsync(string master, NotebookRequest request)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return new() { Error = Unavailable };
        }

        if (!_sessions.TryGetValue(request.SessionId, out var session))
        {
            return Create(master, request);
        }

        if (session.Master != master)
        {
            return new() { Error = Unavailable };
        }

        if (request.Operation == CloseOperation)
        {
            await CloseAsync(session).ConfigureAwait(false);
            return new();
        }

        if (!Allowed(master, session.Scope.Folder))
        {
            await CloseAsync(session).ConfigureAwait(false);
            return new() { Error = "Notebook execution access was revoked or host Full permission is unavailable." };
        }

        return request.Operation == "poll" ? session.Poll(request.RunId) : Run(session, request);
    }

    /// <summary>Creates one bounded kernel scope only after both host and user approval.</summary>
    /// <param name="master">The paired credential hash.</param>
    /// <param name="request">The first run request.</param>
    /// <returns>The quickly accepted run or a refusal.</returns>
    private NotebookReply Create(string master, NotebookRequest request)
    {
        if (request.Operation != "run" || _retired.Contains(request.SessionId))
        {
            return new() { Error = Unavailable };
        }

        if (!request.Approved || !Allowed(master, request.Folder))
        {
            return new() { Error = "Approve this cell and obtain the node owner's exact project grant and host Full permission first." };
        }

        if (_retired.Count + _sessions.Count >= MaximumRetired || !HasCapacity(true))
        {
            return new() { Error = "Notebook capacity is unavailable. Close a session or wait for host resources; retired IDs remain reserved until node restart." };
        }

        var session = new NotebookSession(master, request, _clock);
        _sessions.Add(request.SessionId, session);
        return session.Run(request);
    }

    /// <summary>Accepts another approved cell without changing a session's interpreter or folder.</summary>
    /// <param name="session">The owned session.</param>
    /// <param name="request">The requested cell.</param>
    /// <returns>The accepted or retained result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private NotebookReply Run(NotebookSession session, NotebookRequest request) => request.Approved
        ? session.Run(request, HasCapacity(false))
        : new() { Error = "Approve this cell before executing notebook code." };

    /// <summary>Retires an ID before canceling and disposing its entire kernel process.</summary>
    /// <param name="session">The owned session.</param>
    /// <returns>The complete process cleanup.</returns>
    private async Task CloseAsync(NotebookSession session)
    {
        _ = _sessions.Remove(session.Scope.SessionId);
        _ = _retired.Add(session.Scope.SessionId);
        await session.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Revokes leases and owner grants independently of client connectivity.</summary>
    /// <returns>The background cleanup loop.</returns>
    private async Task ExpireAsync()
    {
        while (await _timer.WaitForNextTickAsync().ConfigureAwait(false))
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var expired = new List<NotebookSession>();
                foreach (var session in _sessions.Values)
                {
                    if (session.Expired(_runningLease, _idleLease) || !Allowed(session.Master, session.Scope.Folder))
                    {
                        expired.Add(session);
                    }
                }

                foreach (var session in expired)
                {
                    await CloseAsync(session).ConfigureAwait(false);
                }
            }
            finally
            {
                _ = _gate.Release();
            }
        }
    }
}
