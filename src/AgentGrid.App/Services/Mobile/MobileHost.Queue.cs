// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Mobile;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Journals mobile follow-ups before allowing desktop queue changes.</summary>
internal sealed partial class MobileHost
{
    /// <summary>Fail-closed bound that never forgets an accepted replay identity.</summary>
    private const int MaxQueueReceipts = 4096;

    /// <summary>Largest accepted follow-up, matching the desktop dispatcher.</summary>
    private const int MaxQueueText = 8000;

    /// <summary>Accepts only a byte-identical, confirmed replay from its original device.</summary>
    /// <param name="previous">The retained claim.</param>
    /// <param name="current">The repeated payload.</param>
    /// <returns>The replay result.</returns>
    private static MobileReply ReplayQueue(MobileReceipt previous, MobileReceipt current)
    {
        if (previous.DeviceId != current.DeviceId || previous.TaskId != current.TaskId
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(previous.Digest), Encoding.UTF8.GetBytes(current.Digest)))
        {
            return new() { Error = "This order identifier already belongs to another follow-up." };
        }

        return previous.Complete
            ? new() { Text = previous.Text }
            : new() { Error = "Delivery is uncertain. Check the task on the desktop before sending another follow-up.", DeliveryUncertain = true };
    }

    /// <summary>Claims an order durably, dispatches once, and records confirmed acceptance.</summary>
    /// <param name="device">The authenticated installation.</param>
    /// <param name="request">The stable follow-up order.</param>
    /// <param name="token">Cancels delivery.</param>
    /// <returns>The original acceptance or safe replay refusal.</returns>
    private async Task<MobileReply> QueueAsync(MobileDevice device, MobileRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.TaskId == Guid.Empty || request.OrderId == Guid.Empty || string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > MaxQueueText)
        {
            return new() { Error = "Provide a valid task, stable order identifier and bounded follow-up." };
        }

        // Preserve legacy queue digests while binding new steering claims to their action.
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Text)));
        var receipt = new MobileReceipt(device.Id, request.OrderId, request.TaskId, request.Action == "queue" ? digest : $"steer:{digest}", false);
        var replay = ClaimQueue(receipt);
        if (replay is not null)
        {
            return replay;
        }

        // Cancellation or an exception leaves an uncertain receipt: the desktop may already have accepted it.
        var reply = await DispatchAsync(device, request, token).ConfigureAwait(false);
        if (!reply.DeliveryUncertain)
        {
            FinishQueue(receipt, reply);
        }

        return reply;
    }

    /// <summary>Checks current grants and saves the pending claim under one lock.</summary>
    /// <param name="receipt">The payload identity.</param>
    /// <returns>A terminal reply, or null when this caller owns the new claim.</returns>
    private MobileReply? ClaimQueue(MobileReceipt receipt)
    {
        lock (_gate)
        {
            var registration = Array.Find(_profile.Registrations, entry => entry.Device.Id == receipt.DeviceId);
            if (registration is not { Device.MayQueue: true })
            {
                return new() { Error = "This device cannot send follow-ups." };
            }

            var previous = Array.Find(_profile.Receipts, entry => entry.OrderId == receipt.OrderId);
            if (previous is not null)
            {
                return ReplayQueue(previous, receipt);
            }

            if (_profile.Receipts.Length >= MaxQueueReceipts)
            {
                return new() { Error = "The retained follow-up receipt limit has been reached. Use the desktop queue." };
            }

            Save(_profile with { Receipts = [.. _profile.Receipts, receipt] });
            return null;
        }
    }

    /// <summary>Retains accepted claims permanently and removes only explicit delivery failures.</summary>
    /// <param name="receipt">The pending claim.</param>
    /// <param name="reply">The desktop's confirmed delivery result.</param>
    private void FinishQueue(MobileReceipt receipt, MobileReply reply)
    {
        lock (_gate)
        {
            var index = Array.FindIndex(_profile.Receipts, entry => entry == receipt);
            if (index < 0)
            {
                return;
            }

            var retained = new List<MobileReceipt>(_profile.Receipts);
            if (reply.Error.Length == 0)
            {
                retained[index] = receipt with { Complete = true, Text = reply.Text };
            }
            else
            {
                retained.RemoveAt(index);
            }

            Save(_profile with { Receipts = [.. retained] });
        }
    }
}
