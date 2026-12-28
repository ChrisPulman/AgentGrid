// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.TestDevices;

/// <summary>Enumerates and opens locally attached application test devices.</summary>
internal interface IDeviceDriver
{
    /// <summary>Checks prerequisites and returns available targets.</summary>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Targets and setup guidance.</returns>
    Task<DeviceInventory> DiscoverAsync(CancellationToken token);

    /// <summary>Opens an exact device identity.</summary>
    /// <param name="id">Opaque platform and device identifier.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>An exclusive control session.</returns>
    Task<IDeviceSession> OpenAsync(string id, CancellationToken token);
}
