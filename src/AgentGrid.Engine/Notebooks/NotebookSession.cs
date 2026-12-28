// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Notebooks;

/// <summary>Owns one stateful kernel and bounded, replay-safe cell results.</summary>
internal sealed class NotebookSession : IAsyncDisposable
{
    /// <summary>The most distinct executions accepted by one session.</summary>
    private const int MaximumRuns = 128;

    /// <summary>The maximum retained plain-text output length per execution.</summary>
    private const int MaximumOutput = 65_536;

    /// <summary>The maximum retained lifecycle failure message.</summary>
    private const int MaximumError = 1024;

    /// <summary>The hard wall-clock deadline including kernel startup.</summary>
    private static readonly TimeSpan _runLimit = TimeSpan.FromMinutes(10);

    /// <summary>Protects the lifecycle, results and lease from background completion.</summary>
    private readonly Lock _gate = new();

    /// <summary>Cancellation of the complete kernel session.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Every accepted execution fingerprint and latest reply, never evicted.</summary>
    private readonly Dictionary<Guid, (string Fingerprint, NotebookReply Reply)> _runs = [];

    /// <summary>The clock supplied by the owning node.</summary>
    private readonly TimeProvider _clock;

    /// <summary>The running or most recently completed background worker.</summary>
    private Task _work = Task.CompletedTask;

    /// <summary>The lazily started process, exclusively owned by this session.</summary>
    private NotebookKernel? _kernel;

    /// <summary>The last authorized run or known-run poll.</summary>
    private long _lastUse;

    /// <summary>Whether a cell or kernel startup is currently executing.</summary>
    private bool _running;

    /// <summary>The only execution whose polls renew a currently running lease.</summary>
    private Guid _activeRun;

    /// <summary>Whether the session is closed or its kernel lifecycle failed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="NotebookSession"/> class.</summary>
    /// <param name="master">The owning paired credential hash.</param>
    /// <param name="scope">The immutable first execution scope.</param>
    /// <param name="clock">The node clock.</param>
    internal NotebookSession(string master, NotebookRequest scope, TimeProvider clock)
    {
        Master = master;
        Scope = scope with { Source = string.Empty };
        _clock = clock;
        _lastUse = clock.GetTimestamp();
    }

    /// <summary>Gets the paired Master that owns the session.</summary>
    internal string Master { get; }

    /// <summary>Gets the immutable initial folder, interpreter and kernel.</summary>
    internal NotebookRequest Scope { get; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        NotebookKernel? kernel;
        Task work;
        lock (_gate)
        {
            _closed = true;
            kernel = _kernel;
            _kernel = null;
            work = _work;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        if (kernel is not null)
        {
            await kernel.DisposeAsync().ConfigureAwait(false);
        }

        await work.ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>Starts one explicitly approved cell or returns its deduplicated state.</summary>
    /// <param name="request">The validated and authorized run.</param>
    /// <param name="hasCapacity">Whether host resources permit a new execution.</param>
    /// <returns>The current cell reply.</returns>
    internal NotebookReply Run(NotebookRequest request, bool hasCapacity = true)
    {
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Source)));
        lock (_gate)
        {
            if (request.Folder != Scope.Folder || request.Interpreter != Scope.Interpreter || request.Kernel != Scope.Kernel)
            {
                return new() { Error = "This notebook session already has a different folder, interpreter or kernel." };
            }

            if (_runs.TryGetValue(request.RunId, out var existing))
            {
                return Repeat(existing, fingerprint, request.RunId);
            }

            if (!hasCapacity)
            {
                return new() { Error = "Wait for host CPU, memory or agent capacity before running another cell." };
            }

            if (_closed || _running || _runs.Count >= MaximumRuns)
            {
                return new() { Error = "Wait for the current cell, or start a new session after a closed kernel or 128 executions." };
            }

            var reply = new NotebookReply { Running = true };
            _runs.Add(request.RunId, (fingerprint, reply));
            _lastUse = _clock.GetTimestamp();
            _activeRun = request.RunId;
            _running = true;
            _work = Task.Run(() => RunAsync(request.RunId, request.Source));
            return reply;
        }
    }

    /// <summary>Reads only an accepted run and renews its session lease.</summary>
    /// <param name="run">The execution identity.</param>
    /// <returns>The retained reply.</returns>
    internal NotebookReply Poll(Guid run)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(run, out var existing))
            {
                return new() { Error = "Unknown notebook execution. Poll the accepted run ID." };
            }

            Renew(run);
            return existing.Reply;
        }
    }

    /// <summary>Checks shorter running leases and longer idle leases under the lifecycle lock.</summary>
    /// <param name="runningLease">The maximum running interval without polling.</param>
    /// <param name="idleLease">The maximum idle interval without authorized activity.</param>
    /// <returns>Whether the kernel must be closed.</returns>
    internal bool Expired(TimeSpan runningLease, TimeSpan idleLease)
    {
        lock (_gate)
        {
            return _closed || _clock.GetElapsedTime(_lastUse) >= (_running ? runningLease : idleLease);
        }
    }

    /// <summary>Bounds plain-text output without retaining untrusted active content.</summary>
    /// <param name="text">The kernel response.</param>
    /// <param name="maximum">The retained prefix length.</param>
    /// <returns>The bounded response prefix.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Bound(string text, int maximum) => text.Length <= maximum ? text : text[..maximum];

    /// <summary>Rejects conflicting execution retries without rerunning the cell.</summary>
    /// <param name="existing">The original execution fingerprint and state.</param>
    /// <param name="fingerprint">The retry's source fingerprint.</param>
    /// <param name="run">The execution being retried.</param>
    /// <returns>The retained state or a conflict.</returns>
    private NotebookReply Repeat((string Fingerprint, NotebookReply Reply) existing, string fingerprint, Guid run)
    {
        if (existing.Fingerprint != fingerprint)
        {
            return new() { Error = "This notebook run ID already belongs to different source." };
        }

        Renew(run);
        return existing.Reply;
    }

    /// <summary>Prevents stale polls for earlier cells from renewing an unrelated active execution.</summary>
    /// <param name="run">The execution being observed.</param>
    private void Renew(Guid run)
    {
        if (_running && _activeRun != run)
        {
            return;
        }

        _lastUse = _clock.GetTimestamp();
    }

    /// <summary>Starts at most one kernel and rejects races with session shutdown.</summary>
    /// <param name="token">The execution and session deadline.</param>
    /// <returns>The owned kernel, or null when closure won the race.</returns>
    private async Task<NotebookKernel?> GetKernelAsync(CancellationToken token)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return null;
            }

            if (_kernel is { } existing)
            {
                return existing;
            }
        }

        var kernel = await NotebookKernel.StartAsync(Scope.Interpreter, Scope.Kernel, Scope.Folder, token).ConfigureAwait(false);
        lock (_gate)
        {
            if (!_closed)
            {
                _kernel = kernel;
                return kernel;
            }
        }

        await kernel.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>Executes off the RPC path and retains a stable, bounded result.</summary>
    /// <param name="run">The unique execution identity.</param>
    /// <param name="source">The approved cell source.</param>
    /// <returns>The background worker.</returns>
    private async Task RunAsync(Guid run, string source)
    {
        NotebookReply reply;
        try
        {
            using var deadline = new CancellationTokenSource(_runLimit, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, deadline.Token);
            var kernel = await GetKernelAsync(linked.Token).ConfigureAwait(false);
            if (kernel is null)
            {
                reply = new() { Error = "The notebook session was closed.", Failed = true };
            }
            else
            {
                var result = await kernel.RunAsync(source, linked.Token).ConfigureAwait(false);
                reply = new() { Output = Bound(result.Output, MaximumOutput), Count = result.Count, Failed = result.Failed };
            }
        }
        catch (Exception exception)
        {
            reply = new() { Error = Bound(exception.Message, MaximumError), Failed = true };
            lock (_gate)
            {
                _closed = true;
            }
        }

        lock (_gate)
        {
            var existing = _runs[run];
            _runs[run] = (existing.Fingerprint, reply);
            _running = false;
        }
    }
}
