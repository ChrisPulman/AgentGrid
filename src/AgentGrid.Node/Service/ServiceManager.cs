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

    /// <summary>Shows or changes whether agents have the rights of an administrator, so that Windows does not ask for them during a task.</summary>
    /// <param name="choice">The rights, or an empty string to show them.</param>
    /// <param name="userSid">The Windows user whose agents the service runs, or an empty string for the current one.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success, or when agents have the rights of an administrator.</returns>
    internal static async Task<int> SetRightsAsync(string choice, string userSid, TextWriter output)
    {
        if (!OperatingSystem.IsWindows())
        {
            await output.WriteLineAsync("Only Windows asks for the rights of an administrator during a task.").ConfigureAwait(false);
            return 1;
        }

        switch (choice)
        {
            case WindowsServiceInstaller.Administrator or "user":
                return await WindowsServiceInstaller.SetRightsAsync(choice == WindowsServiceInstaller.Administrator, userSid, output).ConfigureAwait(false);

            case "":
                {
                    var hasRights = await WindowsServiceInstaller.HasRightsAsync().ConfigureAwait(false);
                    await output.WriteLineAsync(hasRights ? "Agents have the rights of an administrator." : "Agents have the usual rights of the user.").ConfigureAwait(false);
                    return hasRights ? 0 : 1;
                }

            default:
                {
                    await output.WriteLineAsync("Choose user or administrator.").ConfigureAwait(false);
                    return 1;
                }
        }
    }

    /// <summary>Shows or changes whether the installed Windows node stays outside interactive sessions.</summary>
    /// <param name="choice">On, off, or empty for status.</param>
    /// <param name="userSid">The owner or empty for the current user.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success, or when headless mode is enabled.</returns>
    internal static async Task<int> SetHeadlessAsync(string choice, string userSid, TextWriter output)
    {
        if (choice is not ("" or "on" or "off"))
        {
            await output.WriteLineAsync("Choose on or off.").ConfigureAwait(false);
            return 1;
        }

        if (!OperatingSystem.IsWindows())
        {
            await output.WriteLineAsync("Headless service mode is only available on Windows.").ConfigureAwait(false);
            return 1;
        }

        return await WindowsServiceInstaller.SetHeadlessAsync(choice, userSid, output).ConfigureAwait(false);
    }

    /// <summary>Serves the Windows service manager. Only that manager calls this.</summary>
    /// <param name="userSid">The user whose agents the service runs.</param>
    /// <param name="rights">The rights of the agents, or an empty string for the usual ones.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="PlatformNotSupportedException">The operating system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">The service command is invalid.</exception>
    internal static Task<int> RunServiceAsync(string userSid, string rights)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        var options = ServiceConfiguration.Read($"node.exe service {userSid} {rights}", userSid)
            ?? throw new InvalidOperationException("The service command is invalid.");
        System.ServiceProcess.ServiceBase.Run(new WindowsNodeService(userSid, options.IsAdministrator, options.IsHeadless));
        return Task.FromResult(0);
    }
}
