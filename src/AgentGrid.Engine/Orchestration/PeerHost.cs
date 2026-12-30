// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Connects an orchestrator to one host and passes the events of its runs on.</summary>
internal sealed class PeerHost : IAsyncDisposable
{
    /// <summary>Passes events to the runs an orchestrator waits for.</summary>
    private readonly RunRouter _router;

    /// <summary>The link.</summary>
    private readonly NodeLink _link;

    /// <summary>The subscriptions to the link.</summary>
    private readonly MultipleDisposable _subscriptions;

    /// <summary>Handles the host's list of tasks.</summary>
    private readonly Action<PeerHost, RunSummary[], bool> _onRuns;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Holds exhausted installations while their next catalog report is in flight.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _usageHolds = new(StringComparer.Ordinal);

    /// <summary>What is known about the host.</summary>
    private volatile HostView _view = new(default, [], default);

    /// <summary>Whether the next list of runs is the first of a connection.</summary>
    private bool _isFresh = true;

    /// <summary>Whether the host has refused this one before.</summary>
    private bool _wasRefused;

    /// <summary>Whether a connection was tried.</summary>
    private bool _wasTried;

    /// <summary>Initializes a new instance of the <see cref="PeerHost"/> class.</summary>
    /// <param name="member">The host.</param>
    /// <param name="onRuns">Handles the host's list of tasks, and whether it is the first of a connection.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="search">Finds the host again when its address has changed, or <see langword="null"/>.</param>
    public PeerHost(GridMember member, Action<PeerHost, RunSummary[], bool> onRuns, TimeProvider timeProvider, INodeSearch? search)
    {
        Member = member;
        _onRuns = onRuns;
        _timeProvider = timeProvider;
        _router = new(OnRuns, Ask);
        _link = new(CreateEndpoint(member), _router, timeProvider, search);
        _subscriptions = new(
            _link.Link.Subscribe(OnLink),
            _link.Catalog.Subscribe(agents => _view = _view with { Agents = agents }),
            _link.Status.Subscribe(OnStatus));
        _link.Start();
    }

    /// <summary>Gets the host.</summary>
    public GridMember Member { get; private set; }

    /// <summary>Gets what is known about the host.</summary>
    public HostView View => _view;

    /// <summary>Gets a value indicating whether the host can be reached.</summary>
    public bool IsOnline => _view.Link.State == LinkState.Online;

    /// <summary>Gets a value indicating whether the host has no disk space left.</summary>
    public bool IsFull => _view.Status.Disk.State == DiskState.Full;

    /// <summary>Gets a value indicating whether the first attempt to reach the host is over.</summary>
    public bool HasSettled { get; private set; }

    /// <summary>Gets the link for calls that have one answer.</summary>
    public NodeLink Calls => _link;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _subscriptions.Dispose();
        await _link.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Accepts what is new about the host, when it is still the same one.</summary>
    /// <param name="member">The host.</param>
    /// <returns>Whether it is the same.</returns>
    internal bool TryMove(GridMember member)
    {
        var known = Member;
        if ((member.Fingerprint, member.Token, member.TrustHash) != (known.Fingerprint, known.Token, known.TrustHash))
        {
            return false;
        }

        if (member.Port != known.Port || !member.Addresses.AsSpan().SequenceEqual(known.Addresses))
        {
            _link.Move(CreateEndpoint(member));
        }

        Member = member;
        return true;
    }

    /// <summary>Starts a run on the host.</summary>
    /// <param name="run">The run.</param>
    /// <returns>Whether the host was reached.</returns>
    internal bool Start(RemoteRun run)
    {
        run.SelectProvider(this);
        _router.Add(run);
        if (_link.StartRun(run.Request))
        {
            return true;
        }

        _router.Remove(run.Request.RunId);
        return false;
    }

    /// <summary>Follows a run that another orchestrator started. Its events are replayed.</summary>
    /// <param name="run">The run.</param>
    internal void Follow(RemoteRun run)
    {
        run.SelectProvider(this);
        _router.Add(run);
        _ = _link.AttachRun(run.Request.RunId, 0);
    }

    /// <summary>Forgets a run that has ended.</summary>
    /// <param name="runId">The run.</param>
    internal void Forget(Guid runId)
    {
        _router.Remove(runId);
        _link.ForgetRun(runId);
    }

    /// <summary>Stops a run, but still follows it until its agent has ended.</summary>
    /// <param name="runId">The run.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Interrupt(Guid runId) => _link.CancelRun(runId);

    /// <summary>Pauses or resumes the named agent turn on this host.</summary>
    /// <param name="runId">The turn.</param>
    /// <param name="paused">Whether to pause the agent.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetPaused(Guid runId, bool paused) => _link.SetPaused(runId, paused);

    /// <summary>Stops a run, now or as soon as the host can be reached.</summary>
    /// <param name="runId">The run.</param>
    internal void Abandon(Guid runId)
    {
        _router.Remove(runId);
        _link.CancelRun(runId);
    }

    /// <summary>Stops listening to a run without stopping it.</summary>
    /// <param name="runId">The run.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Release(Guid runId) => _router.Remove(runId);

    /// <summary>Gives the host the state of a task.</summary>
    /// <param name="content">The encoded state.</param>
    /// <returns>Whether the host was reached.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SendCheckpoint(ReadOnlyMemory<byte> content) => _link.SendCheckpoint(content);

    /// <summary>Finds an agent of the host.</summary>
    /// <param name="installationId">The agent.</param>
    /// <returns>The agent, or <see langword="null"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal AgentInstallation? FindAgent(string installationId) => Array.Find(_view.Agents, agent => agent.Id == installationId);

    /// <summary>Checks whether it is still open what an agent can do.</summary>
    /// <param name="installationId">The agent.</param>
    /// <returns>Whether the host has not finished its search.</returns>
    internal bool IsChecking(string installationId) =>
        IsOnline && (_view.Agents.Length == 0 || FindAgent(installationId)?.Problem == AgentInstallation.Checking);

    /// <summary>Explains why an agent cannot take work now.</summary>
    /// <param name="installationId">The agent.</param>
    /// <returns>The reason, or an empty string when it can.</returns>
    internal string DescribeProblem(string installationId)
    {
        if (!IsOnline)
        {
            var reason = _view.Link.Reason;
            return string.IsNullOrEmpty(reason) ? $"{Member.Name} cannot be reached" : $"{Member.Name} cannot be reached: {reason}";
        }

        return _usageHolds.TryGetValue(installationId, out var until) && until > _timeProvider.GetUtcNow()
            ? $"usage limit reached, next try at {until:u}"
            : FindAgent(installationId) switch
        {
            _ when IsFull => $"{Member.Name} has no disk space left",
            null => "not attached to its host",
            { IsUsable: false } agent => agent.Problem,
            { } agent when agent.IsAvailable(_timeProvider.GetUtcNow()) => string.Empty,
            { Account: AccountState.NoCredits } agent => $"out of credits, next try at {agent.LimitedUntil:u}",
            { Account: AccountState.UsedUpForNow } agent => $"usage limit reached, next try at {agent.LimitedUntil:u}",
            { } agent => $"usage limit reached until {agent.LimitedUntil:u}",
        };
    }

    /// <summary>Prevents immediate resubmission before the host publishes an exhausted account.</summary>
    /// <param name="installationId">The installation that reported the limit.</param>
    /// <param name="failure">The result of an actual provider invocation.</param>
    internal void RecordOutcome(string installationId, RunFailure failure)
    {
        if (failure != RunFailure.UsageLimit)
        {
            return;
        }

        const int CatalogGraceSeconds = 30;
        var until = _timeProvider.GetUtcNow().AddSeconds(CatalogGraceSeconds);
        if (FindAgent(installationId)?.LimitedUntil is { } reported && reported > _timeProvider.GetUtcNow())
        {
            // The catalog now owns the reset time, including an explicit "Use again".
            _ = _usageHolds.TryRemove(installationId, out _);
            return;
        }

        _ = _usageHolds.AddOrUpdate(installationId, static (_, value) => value, static (_, previous, value) => previous > value ? previous : value, until);
    }

    /// <summary>Describes how to reach a host.</summary>
    /// <param name="member">The host.</param>
    /// <returns>The endpoint.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static NodeEndpoint CreateEndpoint(GridMember member) => new(member.Addresses, member.Port, member.Fingerprint, member.Token);

    /// <summary>Follows changes of the link.</summary>
    /// <param name="link">The state of the link.</param>
    private void OnLink(LinkStatus link)
    {
        _view = _view with { Link = link };
        _isFresh |= link.State != LinkState.Online;

        // Hosts learn about each other at about the same time, so the first refusal is often too early to count.
        HasSettled |= (link.State == LinkState.Offline && _wasTried) || (link.State == LinkState.Refused && _wasRefused);
        _wasRefused |= link.State == LinkState.Refused;
        _wasTried |= link.State == LinkState.Connecting;
    }

    /// <summary>Follows the load of the host. It arrives last, so the host is known completely after it.</summary>
    /// <param name="status">The load.</param>
    private void OnStatus(NodeStatus status)
    {
        _view = _view with { Status = status };
        HasSettled |= status.TotalMemory > 0;
    }

    /// <summary>Continues each run after the connection was lost.</summary>
    /// <param name="runs">The runs the host remembers.</param>
    private void Reattach(RunSummary[] runs)
    {
        foreach (var (id, run) in _router.Runs)
        {
            if (Array.Exists(runs, item => item.RunId == id))
            {
                _ = _link.AttachRun(id, run.Sequence);
            }
            else if (run.Sequence == 0 && !run.IsAdopted)
            {
                _ = _link.StartRun(run.Request);
            }
            else
            {
                run.OnPhase(new(RunPhase.Failed, RunFailure.Unreachable, $"{Member.Name} was restarted and lost this run."));
            }
        }
    }

    /// <summary>Handles the host's list of runs and tasks.</summary>
    /// <param name="runs">The runs and tasks.</param>
    private void OnRuns(RunSummary[] runs)
    {
        var isFirst = _isFresh;
        _isFresh = false;
        if (isFirst)
        {
            Reattach(runs);
        }

        _onRuns(this, runs, isFirst);
    }

    /// <summary>Handles a question of an agent.</summary>
    /// <param name="run">The run.</param>
    /// <param name="approvalId">The host's number of the question.</param>
    /// <param name="question">What the agent wants.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Ask(RemoteRun run, int approvalId, RunQuestion question) => _ = AskAsync(run, approvalId, question);

    /// <summary>Passes a question to the user and the answer back.</summary>
    /// <param name="run">The run.</param>
    /// <param name="approvalId">The host's number of the question.</param>
    /// <param name="question">What the agent wants.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    private async Task AskAsync(RemoteRun run, int approvalId, RunQuestion question)
    {
        var answer = await run.AskAsync(approvalId, question).ConfigureAwait(false);
        if (_router.IsAttached(run))
        {
            _link.ResolveApproval(run.Request.RunId, approvalId, answer);
        }
    }
}
