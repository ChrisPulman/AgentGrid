// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Adds a bounded local emulator snapshot to providers running beside the Master.</summary>
internal static class EmulatorAwareness
{
    /// <summary>Maximum optional discovery delay in seconds.</summary>
    private const int DiscoverySeconds = 2;

    /// <summary>Queries the local server and the authenticated Master's existing device consent.</summary>
    /// <param name="request">Prepared provider request.</param>
    /// <param name="host">Provider host identity.</param>
    /// <param name="cloud">Whether execution is remote.</param>
    /// <param name="node">Host profile.</param>
    /// <param name="owner">Authenticated Master identity.</param>
    /// <param name="token">Attempt lifetime.</param>
    /// <returns>The request with local emulator guidance.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<RunRequest> AddAsync(RunRequest request, Guid host, bool cloud, string node, string? owner, CancellationToken token) =>
        AddAsync(
            request,
            host,
            cloud,
            new AndroidDriver(static (_, arguments, ending) => DeviceProcess.RunLocalAdbAsync(arguments, ending)).DiscoverAsync,
            () => owner is not null && DeviceGrants.Allows(node, owner),
            token);

    /// <summary>Checks local presence without opening, reserving or granting a device session.</summary>
    /// <param name="request">Prepared provider request.</param>
    /// <param name="host">Host that owns the provider process.</param>
    /// <param name="cloud">Whether the provider executes remotely.</param>
    /// <param name="discover">Read-only Android inventory probe.</param>
    /// <param name="allows">Existing owner approval check.</param>
    /// <param name="token">Provider attempt lifetime.</param>
    /// <returns>The request with a factual presence and approval note, when applicable.</returns>
    internal static async Task<RunRequest> AddAsync(
        RunRequest request,
        Guid host,
        bool cloud,
        Func<CancellationToken, Task<DeviceInventory>> discover,
        Func<bool> allows,
        CancellationToken token)
    {
        if (cloud || host == Guid.Empty || request.MasterHostId != host)
        {
            return request;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(DiscoverySeconds));
        DeviceInventory inventory;
        try
        {
            inventory = await discover(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return request;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return request;
        }

        token.ThrowIfCancellationRequested();
        var count = 0;
        foreach (var target in inventory.Targets)
        {
            if (IsEmulator(target.Id))
            {
                count++;
            }
        }

        if (count == 0)
        {
            return request;
        }

        var approval = allows()
            ? "For relevant Android tasks, this Master has host-owner approval for Test Devices, but approval may be revoked; "
                + "ask the user to select and grant a current target before device control"
            : "For relevant Android tasks, Test Devices access is not approved; ask the user for host-owner approval "
                + "(agentgrid-node test-devices allow) and a selected device session, and never grant access yourself or bypass denial";
        var note = $"Local Android emulator availability: {count.ToString(CultureInfo.InvariantCulture)} running authorized emulator(s) detected on the Master host, "
            + $"a snapshot and not a reservation or boot-readiness check. {approval}. "
            + "If the session already supplies AGENTGRID_TEST_DEVICE, use agentgrid-node test-devices status to check it without displaying or logging the key; "
            + "do not read tokens or consent files or change device state beyond the user's task authorization.";
        return request with { Instructions = $"{request.Instructions}\n\n{note}" };
    }

    /// <summary>Recognizes only adb's local emulator serial format, excluding phones and network transports.</summary>
    /// <param name="id">Authorized Android inventory identifier.</param>
    /// <returns>Whether the transport is a local emulator.</returns>
    private static bool IsEmulator(string id)
    {
        const string prefix = "android:emulator-";
        return id.StartsWith(prefix, StringComparison.Ordinal)
            && ushort.TryParse(id.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port != 0;
    }
}
