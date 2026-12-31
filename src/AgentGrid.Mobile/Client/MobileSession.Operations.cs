// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using AgentGrid.Core.Mobile;

namespace AgentGrid.Mobile.Client;

/// <summary>Network operations for the durable phone session.</summary>
internal sealed partial class MobileSession
{
    /// <summary>Checks that retained answer controls still correspond to the exact questions shown.</summary>
    /// <param name="previous">Displayed response.</param>
    /// <param name="next">New response.</param>
    /// <returns>Whether ordered questions and choices match.</returns>
    internal static bool SameQuestions(MobileDetail previous, MobileDetail next)
    {
        if (previous.Questions.Length != next.Questions.Length)
        {
            return false;
        }

        for (var index = 0; index < previous.Questions.Length; index++)
        {
            var left = previous.Questions[index];
            var right = next.Questions[index];
            if (!SameQuestion(left, right))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Adds and selects a Master after successful ticket exchange.</summary>
    /// <param name="ticket">The one-time pairing ticket.</param>
    /// <param name="name">The device name.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The pairing operation.</returns>
    /// <exception cref="InvalidOperationException">The registration identifier already belongs to a saved Master.</exception>
    internal async Task PairAsync(string ticket, string name, CancellationToken token)
    {
        long generation;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = ++_generation;
        }

        var endpoint = await _pair(ticket, name, token).ConfigureAwait(false);
        lock (_sync)
        {
            Check(generation);
            var others = _state.Endpoint is null ? _state.OtherMasters : [.. _state.OtherMasters, _state with { OtherMasters = [] }];
            if (Array.Exists(others, state => state.Endpoint?.DeviceId == endpoint.DeviceId))
            {
                throw new InvalidOperationException("This registration is already saved. Select the existing Master.");
            }

            Commit(new() { Endpoint = endpoint, OtherMasters = others });
            Online = true;
            Status = "Paired. Refresh to load tasks.";
        }
    }

    /// <summary>Drains follow-ups before refreshing the encrypted cache.</summary>
    /// <param name="taskId">Detail to refresh, or empty for the list.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The refresh operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync(Guid taskId, CancellationToken token) => RefreshAsync(taskId, false, token);

    /// <summary>Refreshes a conversation without rescanning the project during background polls.</summary>
    /// <param name="taskId">The selected task.</param>
    /// <param name="skipFiles">Reuse the last file list for the same task.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The refresh operation.</returns>
    internal async Task RefreshAsync(Guid taskId, bool skipFiles, CancellationToken token)
    {
        long operationGeneration;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            operationGeneration = _generation;
        }

        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            long generation;
            lock (_sync)
            {
                Check(operationGeneration);
                generation = operationGeneration;
            }

            await DrainAsync(generation, token).ConfigureAwait(false);
            var list = skipFiles && taskId != Guid.Empty ? null : await RequestAsync(new("list"), token, expectedGeneration: generation).ConfigureAwait(false);
            var detail = taskId == Guid.Empty ? null : await RequestAsync(new("task") { TaskId = taskId, SkipFiles = skipFiles }, token, expectedGeneration: generation).ConfigureAwait(false);
            lock (_sync)
            {
                Check(generation);
                SaveRefresh(list?.Tasks, detail?.Detail, skipFiles, detail?.Grants ?? list?.Grants ?? _state.Grants);
            }
        }
        catch (IOException)
        {
            lock (_sync)
            {
                Check(operationGeneration);
                Offline();
            }
        }
        finally
        {
            ReleaseOperation();
        }
    }

    /// <summary>Persists a stable follow-up identifier for delivery on the next refresh.</summary>
    /// <param name="taskId">The target task.</param>
    /// <param name="text">The follow-up text.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The enqueue operation.</returns>
    /// <exception cref="InvalidOperationException">The pairing does not allow follow-ups.</exception>
    internal async Task SaveFollowUpAsync(Guid taskId, string text, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        long operationGeneration;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            operationGeneration = _generation;
        }

        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                Check(operationGeneration);
                _ = RequireEndpoint();
                if (_state.Grants is { MayQueue: false })
                {
                    throw new InvalidOperationException("This phone cannot steer tasks or queue follow-ups. Pair again with follow-up access.");
                }

                Commit(_state with { Outbox = [.. _state.Outbox, new("queue") { TaskId = taskId, OrderId = Guid.NewGuid(), Text = text }] });
            }
        }
        finally
        {
            ReleaseOperation();
        }
    }

    /// <summary>Sends a live request; approvals and answers are never queued.</summary>
    /// <param name="request">The live operation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <param name="alertDevice">Original pairing for deferred native push registration.</param>
    /// <returns>The host reply.</returns>
    internal async Task<MobileReply> SendAsync(MobileRequest request, CancellationToken token, string? alertDevice = null)
    {
        long operationGeneration;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            operationGeneration = _generation;
        }

        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await RequestAsync(request, token, alertDevice, operationGeneration).ConfigureAwait(false);
        }
        finally
        {
            ReleaseOperation();
        }
    }

    /// <summary>Compares response contents so identical polls avoid encryption and storage writes.</summary>
    /// <param name="previous">The cached response.</param>
    /// <param name="next">The received response.</param>
    /// <returns>Whether all displayed detail is unchanged.</returns>
    private static bool SameDetail(MobileDetail? previous, MobileDetail? next) =>
        previous is null || next is null
            ? previous == next
            : previous.Task == next.Task && previous.Answer == next.Answer && previous.Revision == next.Revision
                && previous.Files.AsSpan().SequenceEqual(next.Files) && SameQuestions(previous, next);

    /// <summary>Compares approval options by value across network responses.</summary>
    /// <param name="left">Cached question.</param>
    /// <param name="right">New question.</param>
    /// <returns>Whether the approval still matches.</returns>
    private static bool SameQuestion(MobileQuestion left, MobileQuestion right) =>
        left.Title == right.Title && left.Text == right.Text && left.Permission == right.Permission && left.Options.AsSpan().SequenceEqual(right.Options);

    /// <summary>Offers recovery specific to the requested delivery mode.</summary>
    /// <param name="request">Submitted request.</param>
    /// <param name="reply">Master acknowledgement.</param>
    /// <returns>Connection status.</returns>
    private static string DescribeReply(MobileRequest request, MobileReply reply) =>
        string.IsNullOrEmpty(reply.Error) ? "Connected." : request.Action switch
        {
            "queue" => $"Host refused: {reply.Error} Discard pending follow-ups or resolve the task and refresh.",
            "steer" when reply.DeliveryUncertain => $"Delivery unconfirmed. {reply.Error}",
            "steer" => $"Not sent. {reply.Error} Check the Master version and this phone's follow-up access.",
            _ => $"Host refused: {reply.Error}",
        };

    /// <summary>Persists only new information for the current pairing.</summary>
    /// <param name="list">The optional refreshed inbox.</param>
    /// <param name="detail">The optional refreshed conversation.</param>
    /// <param name="skipFiles">Whether this poll omitted the workspace scan.</param>
    /// <param name="grants">Last known access for this pairing.</param>
    private void SaveRefresh(MobileTask[]? list, MobileDetail? detail, bool skipFiles, MobileGrants? grants)
    {
        var next = detail ?? _state.Detail;
        if (skipFiles && next is not null && _state.Detail is { } previous && next.Task.TaskId == previous.Task.TaskId)
        {
            next = next with { Files = previous.Files };
        }

        var tasks = list ?? UpdatedTasks(next);
        if (_state.Grants != grants || !_state.Tasks.AsSpan().SequenceEqual(tasks) || !SameDetail(_state.Detail, next))
        {
            Commit(_state with { Tasks = tasks, Detail = next, Grants = grants });
        }
    }

    /// <summary>Updates the visible task without a second TLS connection for the entire inbox.</summary>
    /// <param name="detail">The foreground conversation.</param>
    /// <returns>The previous task list or a copy with its changed summary.</returns>
    private MobileTask[] UpdatedTasks(MobileDetail? detail)
    {
        var tasks = _state.Tasks;
        if (detail is null)
        {
            return tasks;
        }

        var index = Array.FindIndex(tasks, task => task.TaskId == detail.Task.TaskId);
        if (index < 0 || tasks[index] == detail.Task)
        {
            return tasks;
        }

        var updated = (MobileTask[])tasks.Clone();
        updated[index] = detail.Task;
        return updated;
    }

    /// <summary>Releases an operation unless the session has been disposed.</summary>
    private void ReleaseOperation()
    {
        lock (_sync)
        {
            if (!_disposed)
            {
                _ = _operations.Release();
            }
        }
    }

    /// <summary>Reports connection loss while retaining encrypted cached information.</summary>
    private void Offline()
    {
        lock (_sync)
        {
            Online = false;
            Status = "Offline. Cached tasks are available; pending follow-ups will retry on refresh. Approvals require a connection.";
        }
    }

    /// <summary>Gets the endpoint required for authenticated requests.</summary>
    /// <returns>The current endpoint.</returns>
    /// <exception cref="InvalidOperationException">The device is not paired.</exception>
    private MobileEndpoint RequireEndpoint() => _state.Endpoint ?? throw new InvalidOperationException("Pair this device first.");

    /// <summary>Drains the durable queue in order, stopping on a refusal.</summary>
    /// <param name="generation">The original pairing generation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The delivery operation.</returns>
    private async Task DrainAsync(long generation, CancellationToken token)
    {
        while (true)
        {
            MobileRequest pending;
            lock (_sync)
            {
                Check(generation);
                if (_state.Outbox.Length == 0)
                {
                    return;
                }

                pending = _state.Outbox[0];
            }

            _ = await RequestAsync(pending, token, expectedGeneration: generation).ConfigureAwait(false);
            lock (_sync)
            {
                Check(generation);
                if (_state.Outbox.Length > 0 && _state.Outbox[0].OrderId == pending.OrderId)
                {
                    Commit(_state with { Outbox = _state.Outbox[1..] });
                }
            }
        }
    }

    /// <summary>Sends against an immutable pairing generation and handles revocation.</summary>
    /// <param name="request">The operation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <param name="alertDevice">Expected push registration identity after waiting for other operations.</param>
    /// <param name="expectedGeneration">The original operation pairing generation.</param>
    /// <returns>The successful reply.</returns>
    /// <exception cref="InvalidOperationException">The host refused the request.</exception>
    /// <exception cref="OperationCanceledException">A deferred registration belongs to a different pairing.</exception>
    private async Task<MobileReply> RequestAsync(MobileRequest request, CancellationToken token, string? alertDevice = null, long? expectedGeneration = null)
    {
        MobileEndpoint endpoint;
        long generation;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (expectedGeneration is { } expected)
            {
                Check(expected);
            }

            if (alertDevice is not null && (alertDevice.Length == 0 || alertDevice != AlertDevice))
            {
                throw new OperationCanceledException("Pairing changed before notification registration.");
            }

            endpoint = RequireEndpoint();
            generation = _generation;
        }

        try
        {
            var reply = await _send(endpoint, request, token).ConfigureAwait(false);
            lock (_sync)
            {
                Check(generation);
                Online = true;
                if (alertDevice is not null && !string.IsNullOrEmpty(reply.Error))
                {
                    return new() { Error = "The Master declined alert registration. Check device permissions in Mobile devices." };
                }

                Status = DescribeReply(request, reply);
                if (!string.IsNullOrEmpty(reply.Error))
                {
                    throw new InvalidOperationException(Status);
                }
            }

            return reply;
        }
        catch (AuthenticationException)
        {
            lock (_sync)
            {
                Check(generation);
                Revoke();
            }

            throw;
        }
        catch (IOException)
        {
            lock (_sync)
            {
                Check(generation);
                Offline();
            }

            throw;
        }
    }

    /// <summary>Drops active access even if local storage cannot remove the encrypted snapshot.</summary>
    private void Revoke()
    {
        _generation++;
        Online = false;
        try
        {
            RemoveActive();
            Status = Paired ? "Previous Master revoked access. Its cached data and credentials were cleared." : "Device access was revoked. Cached data and credentials were cleared. Pair again.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state = new();
            Status = "Device access was revoked. Clear this app's local data before reopening it. The encrypted cache could not be removed.";
        }
    }
}
