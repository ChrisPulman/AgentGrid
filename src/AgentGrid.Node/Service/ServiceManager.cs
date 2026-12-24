// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node.Service;

/// <summary>Installs the node with the service manager of the current operating system.</summary>
internal static class ServiceManager
{
    /// <summary>Installs and starts the service.</summary>
    /// <param name="userSid">The Windows user whose agents the service runs, or an empty string for the current one.</param>
    /// <param name="port">The port to open in Windows Firewall, or an empty string to follow the settings.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="PlatformNotSupportedException">The operating system is not supported.</exception>
    internal static Task<int> InstallAsync(string userSid, string port, TextWriter output)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsServiceInstaller.InstallAsync(userSid, port, output);
        }

        if (OperatingSystem.IsLinux())
        {
            return SystemdInstaller.InstallAsync(output);
        }

        return OperatingSystem.IsMacOS() ? LaunchdInstaller.InstallAsync(output) : throw new PlatformNotSupportedException();
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="PlatformNotSupportedException">The operating system is not supported.</exception>
    internal static Task<int> UninstallAsync(TextWriter output)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsServiceInstaller.UninstallAsync(output);
        }

        if (OperatingSystem.IsLinux())
        {
            return SystemdInstaller.UninstallAsync(output);
        }

        return OperatingSystem.IsMacOS() ? LaunchdInstaller.UninstallAsync(output) : throw new PlatformNotSupportedException();
    }

    /// <summary>Checks whether the node starts together with this computer.</summary>
    /// <returns>Whether it does.</returns>
    internal static Task<bool> IsInstalledAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsServiceInstaller.IsInstalledAsync();
        }

        return OperatingSystem.IsLinux() ? SystemdInstaller.IsInstalledAsync() : Task.FromResult(LaunchdInstaller.IsInstalled());
    }

    /// <summary>Serves the Windows service manager. Only that manager calls this.</summary>
    /// <param name="userSid">The user whose agents the service runs.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="PlatformNotSupportedException">The operating system is not Windows.</exception>
    internal static Task<int> RunServiceAsync(string userSid)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        System.ServiceProcess.ServiceBase.Run(new WindowsNodeService(userSid));
        return Task.FromResult(0);
    }
}
