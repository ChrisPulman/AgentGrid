// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Chooses the sampler for the current operating system.</summary>
internal static class HostSampler
{
    /// <summary>Creates the sampler.</summary>
    /// <returns>The sampler.</returns>
    /// <exception cref="PlatformNotSupportedException">The operating system is not supported.</exception>
    internal static IHostSampler Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsHostSampler();
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxHostSampler();
        }

        return OperatingSystem.IsMacOS()
            ? new MacHostSampler()
            : throw new PlatformNotSupportedException("AgentGrid nodes run on Windows, Linux and macOS.");
    }
}
