// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Limits virtual device identifiers to local providers on their owning host.</summary>
internal static class TaskDeviceRouting
{
    /// <summary>Marks an out-of-scope execution without forwarding a host or serial.
    /// A null selection would allow a previously approved relay on the wrong host.</summary>
    internal static readonly TaskDevice Elsewhere = new(Guid.Empty, "elsewhere");

    /// <summary>Selects only a device that this local execution can use.</summary>
    /// <param name="device">The task selection.</param>
    /// <param name="host">The execution host, independently of the user's host.</param>
    /// <param name="hosted">Whether the provider executes in the cloud.</param>
    /// <returns>The applicable selection, an exclusion marker, or no task preference.</returns>
    internal static TaskDevice? Select(TaskDevice? device, Guid host, bool hosted) =>
        device is not null && (hosted || device.HostId != host) ? Elsewhere : device;
}
