// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Threading.Channels;
using AgentGrid.Core.Mobile;
using Avalonia.Threading;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Registers native destinations and observes only actionable task transitions.</summary>
internal sealed partial class MobileHost
{
    /// <summary>Task polling interval in seconds.</summary>
    private const int AlertPollSeconds = 5;

    /// <summary>Gets the task observation interval.</summary>
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(AlertPollSeconds);

    /// <summary>Detects a new question or the transition from an active task to a finished task.</summary>
    /// <param name="task">The current summary.</param>
    /// <param name="previous">The prior summary states.</param>
    /// <returns>Whether a single generic alert is warranted.</returns>
    private static bool AlertTransition(MobileTask task, Dictionary<Guid, (bool Active, bool NeedsAnswer)> previous) =>
        previous.TryGetValue(task.TaskId, out var before)
            ? (task.NeedsAnswer && !before.NeedsAnswer) || (!task.Active && before.Active)
            : task.NeedsAnswer;

    /// <summary>Checks native destination bounds and syntax without accepting arbitrary endpoints.</summary>
    /// <param name="request">The destination request.</param>
    /// <returns>Whether the registration is valid.</returns>
    private static bool ValidPushRegistration(MobileRequest request) => request.PushToken.Length == 0
        || Push.MobilePushSender.ValidToken(request.Platform, request.PushToken);

    /// <summary>Transfers native-token ownership so a destination cannot receive duplicate registrations.</summary>
    /// <param name="entries">The cloned registration array.</param>
    /// <param name="owner">The destination's current owner.</param>
    private static void RemoveDuplicateDestinations(MobileRegistration[] entries, int owner)
    {
        var selected = entries[owner];
        if (selected.Destination.Length == 0)
        {
            return;
        }

        for (var index = 0; index < entries.Length; index++)
        {
            if (index != owner && entries[index].Platform == selected.Platform && entries[index].Destination == selected.Destination)
            {
                entries[index] = entries[index] with { Platform = string.Empty, Destination = string.Empty };
            }
        }
    }

    /// <summary>Observes task changes while at least one device has opted in.</summary>
    /// <param name="token">The listener lifetime.</param>
    /// <returns>The monitor operation.</returns>
    private async Task MonitorAsync(CancellationToken token)
    {
        const int capacity = 64;
        var queue = Channel.CreateBounded<(Guid TaskId, MobileRegistration[] Devices)>(new BoundedChannelOptions(capacity) { SingleReader = true, SingleWriter = true });
        var delivery = SendPendingAsync(queue.Reader, token);
        try
        {
            await ObserveAsync(queue.Writer, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The listener has stopped.
        }
        finally
        {
            _ = queue.Writer.TryComplete();
            await delivery.ConfigureAwait(false);
        }
    }

    /// <summary>Delivers queued transitions in order while the monitor keeps sampling.</summary>
    /// <param name="reader">Bounded in-memory alerts.</param>
    /// <param name="token">The listener lifetime.</param>
    /// <returns>The delivery loop.</returns>
    private async Task SendPendingAsync(ChannelReader<(Guid TaskId, MobileRegistration[] Devices)> reader, CancellationToken token)
    {
        try
        {
            await foreach (var alert in reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                await DeliverAlertAsync(alert.TaskId, alert.Devices, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Discard pending alerts on shutdown.
        }
    }

    /// <summary>Records transitions with the set of destinations authorized at observation time.</summary>
    /// <param name="writer">Pending alerts, with backpressure at capacity.</param>
    /// <param name="token">The listener lifetime.</param>
    /// <returns>The polling loop.</returns>
    private async Task ObserveAsync(ChannelWriter<(Guid TaskId, MobileRegistration[] Devices)> writer, CancellationToken token)
    {
        var previous = new Dictionary<Guid, (bool Active, bool NeedsAnswer)>();
        var initialized = false;
        using var timer = new PeriodicTimer(PollInterval);
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            // Take both snapshots on the same dispatcher turn. A device may pair while the poll waits for the UI.
            var (registrations, tasks) = await Dispatcher.UIThread.InvokeAsync(
                () =>
                {
                    var devices = AlertRegistrations();
                    return (devices, devices.Length == 0 ? Array.Empty<MobileTask>() : _tasks());
                },
                DispatcherPriority.Background,
                token);
            if (registrations.Length == 0)
            {
                previous.Clear();
                initialized = false;
                continue;
            }

            var current = new Dictionary<Guid, (bool Active, bool NeedsAnswer)>();
            foreach (var task in tasks)
            {
                current[task.TaskId] = (task.Active, task.NeedsAnswer);
                if (initialized && AlertTransition(task, previous))
                {
                    await writer.WriteAsync((task.TaskId, registrations), token).ConfigureAwait(false);
                }
            }

            previous = current;
            initialized = true;
        }
    }

    /// <summary>Registers, rotates or clears a destination within the current device grant.</summary>
    /// <param name="device">The authenticated registration.</param>
    /// <param name="request">The requested native destination.</param>
    /// <returns>A credential-free result.</returns>
    private MobileReply RegisterPush(MobileDevice device, MobileRequest request)
    {
        if (!ValidPushRegistration(request))
        {
            return new() { Error = "The notification registration is invalid." };
        }

        string replyText;
        lock (_gate)
        {
            var entries = (MobileRegistration[])_profile.Registrations.Clone();
            var index = Array.FindIndex(entries, entry => entry.Device.Id == device.Id);
            if (index < 0 || (!entries[index].Device.Alerts && request.PushToken.Length > 0))
            {
                return new() { Error = "Notifications are not permitted for this device." };
            }

            var platform = request.PushToken.Length == 0 ? string.Empty : request.Platform;
            entries[index] = entries[index] with { Platform = platform, Destination = request.PushToken };
            RemoveDuplicateDestinations(entries, index);
            Save(_profile with { Registrations = entries });
            replyText = _push.Supports(platform)
                ? "Notifications registered."
                : "Notifications registered. Owner push credentials are required.";
            if (request.PushToken.Length == 0)
            {
                replyText = "Notifications disabled on this phone.";
            }

            AlertStatus = replyText;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new() { DeviceId = device.Id, Text = replyText };
    }

    /// <summary>Snapshots currently permitted provider destinations.</summary>
    /// <returns>Eligible registrations.</returns>
    private MobileRegistration[] AlertRegistrations()
    {
        lock (_gate)
        {
            var entries = new List<MobileRegistration>();
            foreach (var entry in _profile.Registrations)
            {
                if (entry.Device.Alerts && entry.Destination.Length > 0 && _push.Supports(entry.Platform))
                {
                    entries.Add(entry);
                }
            }

            return [.. entries];
        }
    }

    /// <summary>Rechecks revocation, grant changes and native token rotation immediately before delivery.</summary>
    /// <param name="registration">The previously observed registration.</param>
    /// <returns>Whether the destination still belongs to this opted-in device.</returns>
    private bool AlertAuthorized(MobileRegistration registration)
    {
        lock (_gate)
        {
            foreach (var entry in _profile.Registrations)
            {
                if (entry.Device.Id == registration.Device.Id && ReferenceEquals(entry, registration) && entry.Device.Alerts
                    && entry.Platform == registration.Platform && entry.Destination == registration.Destination)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Delivers one generic task event to the still-authorized destination snapshot.</summary>
    /// <param name="taskId">The task identity only.</param>
    /// <param name="registrations">The eligible device snapshot.</param>
    /// <param name="token">The listener lifetime.</param>
    /// <returns>The delivery operation.</returns>
    private async Task DeliverAlertAsync(Guid taskId, MobileRegistration[] registrations, CancellationToken token)
    {
        var attempted = 0;
        var accepted = 0;
        foreach (var registration in registrations)
        {
            token.ThrowIfCancellationRequested();
            if (!AlertAuthorized(registration))
            {
                continue;
            }

            attempted++;
            if (await _push.SendAsync(registration.Platform, registration.Destination, registration.Device.Id, taskId, token).ConfigureAwait(false))
            {
                accepted++;
            }
        }

        if (attempted == 0 || token.IsCancellationRequested)
        {
            return;
        }

        AlertStatus = $"Last alert · Providers accepted {accepted} of {attempted} notifications.";
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
