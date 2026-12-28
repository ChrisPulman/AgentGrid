// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Runs one approved cell at a time over the authenticated node connection.</summary>
internal sealed partial class NotebookPane
{
    /// <summary>Length of a session or operation nonce.</summary>
    private const int NonceLength = 16;

    /// <summary>Maximum time for an individual node exchange.</summary>
    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(12);

    /// <summary>The execution host pinned for the life of the kernel.</summary>
    private NodeLink? _link;

    /// <summary>The pinned kernel identity.</summary>
    private NotebookRequest? _session;

    /// <summary>Cancellation for the active cell.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>The task owning all outstanding communication.</summary>
    private Task _operation = Task.CompletedTask;

    /// <summary>Gets a value indicating whether a cell is running or stopping.</summary>
    public bool Running { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether a kernel is attached.</summary>
    public bool HasSession => _session is not null;

    /// <summary>Interrupts a cell by ending its kernel and awaits the shutdown acknowledgement.</summary>
    /// <returns>The pending shutdown.</returns>
    internal async Task StopAsync()
    {
        if (Running)
        {
            var pending = _operation;
            if (_stop is { } cancellation)
            {
                await cancellation.CancelAsync();
            }

            await pending;
            return;
        }

        if (HasSession)
        {
            _operation = EndSessionAsync();
        }

        await _operation;
    }

    /// <summary>Describes confirmed and uncertain shutdown separately.</summary>
    /// <param name="stopped">Whether the node acknowledged the request.</param>
    /// <returns>The status line.</returns>
    private static string StopMessage(bool stopped) => stopped ? "Kernel stopped. State cleared." : "Shutdown unconfirmed. The node lease will expire.";

    /// <summary>Bounds each exchange without automatically resubmitting a cell.</summary>
    /// <param name="link">The pinned connection.</param>
    /// <param name="request">The operation.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The current state.</returns>
    private static async Task<NotebookReply> CallAsync(NodeLink link, NotebookRequest request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(_requestTimeout);
        return await HostCalls.NotebookAsync(link, request, timeout.Token).ConfigureAwait(false);
    }

    /// <summary>Snapshots the visible choices without trusting file metadata.</summary>
    /// <param name="place">The selected project replica.</param>
    /// <returns>An unapproved request.</returns>
    private NotebookRequest CreateRequest(PlaceViewModel place) => new("run")
    {
        SessionId = _session?.SessionId ?? new Guid(RandomNumberGenerator.GetBytes(NonceLength)),
        RunId = new(RandomNumberGenerator.GetBytes(NonceLength)),
        Folder = place.Path,
        Interpreter = Interpreter,
        Kernel = Kernel,
        Source = Source,
    };

    /// <summary>Rejects stale approvals after changing settings, cells or hosts.</summary>
    /// <param name="link">The reviewed connection.</param>
    /// <param name="request">The reviewed code and parameters.</param>
    /// <param name="index">The reviewed cell.</param>
    private void Approve(NodeLink link, NotebookRequest request, int index)
    {
        if (!CanRun || index != SelectedIndex || Source != request.Source || Interpreter != request.Interpreter || Kernel != request.Kernel || !Matches(link, request))
        {
            Status = "Execution cancelled because the selection changed. Review again.";
            return;
        }

        _link = link;
        _session = request;
        Raise(nameof(HasSession));
        _operation = ExecuteAsync(link, request with { Approved = true }, index);
    }

    /// <summary>Checks that the execution location still belongs to this project.</summary>
    /// <param name="link">The reviewed host.</param>
    /// <param name="request">The parameters before approval.</param>
    /// <returns>Whether execution may proceed.</returns>
    private bool Matches(NodeLink link, NotebookRequest request) =>
        Place is { } place && place.Path == request.Folder && _file.Project.Places.Contains(place)
        && _main.FindHost(place.HostId) is { IsOnline: true } host && host.Link == link
        && (_session is null || (_session.SessionId == request.SessionId && link == _link));

    /// <summary>Starts the approved cell once and polls the same run until completion.</summary>
    /// <param name="link">The pinned node.</param>
    /// <param name="request">The approved operation.</param>
    /// <param name="index">The selected cell.</param>
    /// <returns>The reviewed result or shutdown on failure.</returns>
    private async Task ExecuteAsync(NodeLink link, NotebookRequest request, int index)
    {
        const int pollDelay = 250;
        Running = true;
        Status = "Running on the selected node…";
        _pending = null;
        UpdateCell();
        using var stop = new CancellationTokenSource();
        _stop = stop;
        try
        {
            var reply = await CallAsync(link, request, stop.Token);
            var poll = request with { Operation = "poll", Approved = false, Source = string.Empty };
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(pollDelay));
            while (reply.Running && string.IsNullOrEmpty(reply.Error))
            {
                _ = await timer.WaitForNextTickAsync(stop.Token);
                reply = await CallAsync(link, poll, stop.Token);
            }

            stop.Token.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(reply.Error))
            {
                await ReleaseAsync();
                Status = reply.Error;
                return;
            }

            _pending = reply;
            _resultIndex = index;
            Status = reply.Failed ? "Cell failed. Review the error before applying." : $"Execution {reply.Count} finished. Review the result before applying.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            var stopped = await ReleaseAsync();
            Status = stop.IsCancellationRequested ? StopMessage(stopped) : $"Execution interrupted. {error.Message}";
        }
        finally
        {
            _stop = null;
            Running = false;
            UpdateCell();
        }
    }

    /// <summary>Shuts down an idle kernel.</summary>
    /// <returns>The shutdown task.</returns>
    private async Task EndSessionAsync()
    {
        Running = true;
        UpdateCell();
        Status = StopMessage(await ReleaseAsync());
        Running = false;
        UpdateCell();
    }

    /// <summary>Always requests shutdown independently of the cancelled polling token.</summary>
    /// <returns>Whether the node acknowledged shutdown.</returns>
    private async Task<bool> ReleaseAsync()
    {
        try
        {
            if (_session is null || _link is null)
            {
                return true;
            }

            var close = _session with { Operation = "close", Source = string.Empty, Approved = false };
            return string.IsNullOrEmpty((await CallAsync(_link, close, CancellationToken.None)).Error);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return false;
        }
        finally
        {
            _link = null;
            _session = null;
            Raise(nameof(HasSession));
        }
    }
}
