// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Adds a bounded emulator snapshot on the host actually running the provider.</summary>
internal static class EmulatorAwareness
{
    /// <summary>Maximum optional discovery delay in seconds.</summary>
    private const int DiscoverySeconds = 2;

    /// <summary>Discovers only local transports using the authenticated run owner's existing consent.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="cloud">Whether execution is cloud hosted.</param>
    /// <param name="node">Node profile.</param>
    /// <param name="owner">Authenticated submitting identity.</param>
    /// <param name="token">Attempt lifetime.</param>
    /// <returns>Provider request with safe testing guidance.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<RunRequest> AddAsync(RunRequest request, Guid host, bool cloud, string node, string? owner, CancellationToken token) =>
        AddAsync(request, host, cloud, DiscoverAsync, () => owner is not null && DeviceGrants.Allows(node, owner), token);

    /// <summary>Checks presence without opening, reserving or granting a device session.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="cloud">Whether execution is cloud hosted.</param>
    /// <param name="discover">Read-only local inventory probe.</param>
    /// <param name="allows">Authenticated owner's current approval.</param>
    /// <param name="token">Attempt lifetime.</param>
    /// <returns>Provider request with a factual snapshot.</returns>
    internal static async Task<RunRequest> AddAsync(
        RunRequest request,
        Guid host,
        bool cloud,
        Func<CancellationToken, Task<DeviceInventory>> discover,
        Func<bool> allows,
        CancellationToken token)
    {
        if (cloud)
        {
            return request with { Device = null };
        }

        if (host == Guid.Empty)
        {
            return request;
        }

        var local = request.MasterHostId == host;
        if (!CanDiscover(local, allows))
        {
            return request;
        }

        if (request.Device is { } elsewhere && elsewhere.HostId != host)
        {
            return Note(request, "The task-selected emulator belongs to another host. Run device testing on its selected host through "
                + "an approved AgentGrid device session; do not substitute a local device.");
        }

        var inventory = await SnapshotAsync(discover, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var targets = Array.FindAll(inventory.Targets, static target => TaskDevice.IsVirtual(target.Id));
        if (targets.Length == 0)
        {
            return Unavailable(request);
        }

        var approved = allows();
        return !local && !approved ? request : Note(request, Describe(request, targets, approved));
    }

    /// <summary>Limits unapproved inventory discovery to a verified local Master.</summary>
    /// <param name="local">Whether this is the verified Master host.</param>
    /// <param name="allows">Authenticated owner's consent.</param>
    /// <returns>Whether presence discovery is permitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanDiscover(bool local, Func<bool> allows) => local || allows();

    /// <summary>Bounds optional discovery without hiding caller cancellation.</summary>
    /// <param name="discover">Read-only inventory probe.</param>
    /// <param name="token">Attempt lifetime.</param>
    /// <returns>Snapshot or an empty optional result.</returns>
    private static async Task<DeviceInventory> SnapshotAsync(Func<CancellationToken, Task<DeviceInventory>> discover, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(DiscoverySeconds));
        try
        {
            return await discover(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new([], string.Empty);
        }
        catch (Exception error) when (IsOptionalFailure(error))
        {
            return new([], string.Empty);
        }
    }

    /// <summary>Describes presence without exposing identifiers until approval is confirmed.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="targets">Local emulator snapshot.</param>
    /// <param name="approved">Current owner consent.</param>
    /// <returns>Device testing guidance.</returns>
    private static string Describe(RunRequest request, DeviceTarget[] targets, bool approved)
    {
        var approval = approved
            ? "This Master has host-owner approval for Test Devices, but approval may be revoked; use only the user's approved current device session"
            : "Test Devices access is not approved; ask the user for host-owner approval (agentgrid-node test-devices allow) "
                + "and a selected device session, and never grant access yourself or bypass denial";
        var note = $"Local Android/iOS emulator availability: {targets.Length.ToString(CultureInfo.InvariantCulture)} running authorized emulator(s) "
            + $"detected on this execution host, a snapshot and not a reservation or boot-readiness check. {approval}. ";
        if (approved)
        {
            note += $"Available local emulator target IDs: {string.Join(", ", Array.ConvertAll(targets, static target => target.Id))}. ";
            note += SelectionGuidance(request, targets);
        }

        return note + "If the session supplies AGENTGRID_TEST_DEVICE, use agentgrid-node test-devices status to verify its target "
            + "matches the task selection or your announced automatic choice, without displaying or logging the key. "
            + "Use agentgrid-node test-devices frame, tap, swipe, portrait or landscape through that approved session for testing "
            + "within the user's task authorization; Android also supports back, home, recents and hold. "
            + "If the session is missing, disconnected, stale, denied or points to another target, stop device operations and ask the user "
            + "to reopen the chosen session. Never read tokens or consent files, grant access yourself, or bypass AgentGrid device controls.";
    }

    /// <summary>Lets automatic task testing choose deliberately from approved local options.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="targets">Approved emulator snapshot.</param>
    /// <returns>Explicit choice or automatic selection instructions.</returns>
    private static string SelectionGuidance(RunRequest request, DeviceTarget[] targets)
    {
        if (request.Device is not { } selection)
        {
            return "For relevant Android or iOS tasks, ask the user to select an emulator and open an approved AgentGrid device session before testing. ";
        }

        if (selection.TargetId == "auto")
        {
            return "The task requests automatic emulator selection. Choose the best matching listed emulator for the project's platform and task, "
                + "and tell the user which target ID you chose and why. Request an approved AgentGrid session for that chosen ID before testing; "
                + "automatic selection does not grant permission or create a session. If the appropriate platform is unclear, ask the user. ";
        }

        return Array.Exists(targets, target => string.Equals(target.Id, selection.TargetId, StringComparison.Ordinal))
            ? $"Use the task-selected emulator {selection.TargetId} explicitly for relevant task testing; never substitute another target. "
            : "The task-selected emulator is unavailable; ask the user to reconnect or select and approve a current target, "
                + "and do not substitute another device. ";
    }

    /// <summary>Preserves ordinary runs and reports a stale explicit selection without exposing its identifier.</summary>
    /// <param name="request">Provider request.</param>
    /// <returns>Request with safe unavailable guidance when explicitly selected.</returns>
    private static RunRequest Unavailable(RunRequest request) => request.Device is null
        ? request
        : Note(request, "The task-selected emulator could not be confirmed on this host. Ask the user to reconnect or select a current approved "
            + "AgentGrid device session before testing; do not substitute another device or bypass device controls.");

    /// <summary>Appends device context to the prepared instructions.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="note">Safe device guidance.</param>
    /// <returns>Updated provider request.</returns>
    private static RunRequest Note(RunRequest request, string note) => request with { Instructions = $"{request.Instructions}\n\n{note}" };

    /// <summary>Discovers both supported platforms independently so a missing SDK does not hide the other.</summary>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Local emulator inventory.</returns>
    private static async Task<DeviceInventory> DiscoverAsync(CancellationToken token)
    {
        var android = ProbeAsync(new AndroidDriver(static (_, arguments, ending) => DeviceProcess.RunLocalAdbAsync(arguments, ending)).DiscoverAsync, token);
        var ios = OperatingSystem.IsMacOS() ? ProbeAsync(new IosDriver().DiscoverAsync, token) : Task.FromResult(new DeviceInventory([], string.Empty));
        var inventories = await Task.WhenAll(android, ios).ConfigureAwait(false);
        return new([.. inventories[0].Targets, .. inventories[1].Targets], string.Empty);
    }

    /// <summary>Ignores optional tool failures while preserving attempt cancellation.</summary>
    /// <param name="discover">Platform discovery adapter.</param>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Available platform targets.</returns>
    private static async Task<DeviceInventory> ProbeAsync(Func<CancellationToken, Task<DeviceInventory>> discover, CancellationToken token)
    {
        try
        {
            return await discover(token).ConfigureAwait(false);
        }
        catch (Exception error) when (IsOptionalFailure(error))
        {
            return new([], string.Empty);
        }
    }

    /// <summary>Recognizes optional local tool failures.</summary>
    /// <param name="error">Discovery failure.</param>
    /// <returns>Whether ordinary provider execution may proceed.</returns>
    private static bool IsOptionalFailure(Exception error) =>
        error is IOException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or System.Text.Json.JsonException;
}
