// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Authentication;
using AgentGrid.Core.Mobile;

namespace AgentGrid.Mobile.Client;

/// <summary>Network operations for the durable phone session.</summary>
internal sealed partial class MobileSession
{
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
    internal async Task RefreshAsync(Guid taskId, CancellationToken token)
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
            var list = await RequestAsync(new("list"), token, expectedGeneration: generation).ConfigureAwait(false);
            var detail = taskId == Guid.Empty ? null : await RequestAsync(new("task") { TaskId = taskId }, token, expectedGeneration: generation).ConfigureAwait(false);
            lock (_sync)
            {
                Check(generation);
                Commit(_state with { Tasks = list.Tasks, Detail = detail?.Detail ?? _state.Detail });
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

                Status = string.IsNullOrEmpty(reply.Error) ? "Connected." : $"Host refused: {reply.Error}. Discard pending follow-ups or resolve the task and refresh.";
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
