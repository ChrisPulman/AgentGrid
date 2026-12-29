// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Limits virtual device identifiers to local providers on their owning host.</summary>
internal static class TaskDeviceRouting
{
    /// <summary>Selects only a device that this local execution can use.</summary>
    /// <param name="device">The task selection.</param>
    /// <param name="host">The execution host, independently of the user's host.</param>
    /// <param name="hosted">Whether the provider executes in the cloud.</param>
    /// <returns>The applicable selection, or none.</returns>
    internal static TaskDevice? Select(TaskDevice? device, Guid host, bool hosted) =>
        !hosted && device is { } selected && selected.HostId == host ? selected : null;
}
