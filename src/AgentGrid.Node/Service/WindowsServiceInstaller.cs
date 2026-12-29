// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentGrid.Node.Service;

/// <summary>Installs the node as a Windows service.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsServiceInstaller
{
    /// <summary>The name of the service.</summary>
    internal const string ServiceName = "AgentGridNode";

    /// <summary>Tells the service to give the agents all rights of the user. It is part of the command of the service, which only administrators can change.</summary>
    internal const string Administrator = "administrator";

    /// <summary>The name that people see in the list of services.</summary>
    private const string DisplayName = "AgentGrid Node";

    /// <summary>The name of the program.</summary>
    private const string ProgramName = "agentgrid-node.exe";

    /// <summary>How long the old service may take to release its program.</summary>
    private const int CopyAttempts = 20;

    /// <summary>How many seconds the service may take to stop before it starts again.</summary>
    private const int StartAttempts = 60;

    /// <summary>Gets the service tool.</summary>
    private static string Tool => Path.Combine(Environment.SystemDirectory, "sc.exe");

    /// <summary>Gets what to say when the service is gone.</summary>
    private static string RemovedText => $"The node service is removed. The program in {ProgramFolder} and its settings are kept.{Environment.NewLine}";

    /// <summary>Gets the folder the program is copied to. Only administrators can change it, because the service has high rights.</summary>
    private static string ProgramFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid");

    /// <summary>Installs and starts the service. Windows asks for the rights of an administrator when they are missing.</summary>
    /// <param name="userSid">The user whose agents the service runs, or an empty string for the current one.</param>
    /// <param name="port">The port to open in the firewall, zero to leave the firewall alone, or an empty string to follow the settings.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(string userSid, string port, TextWriter output)
    {
        using var current = WindowsIdentity.GetCurrent();
        var user = new SecurityIdentifier(userSid.Length > 0 ? userSid : current.User!.Value);
        var settings = FirewallCommand.LoadSettings();
        var isShared = settings.IsShared;
        var open = port.Length > 0 ? int.Parse(port, NumberStyles.None, CultureInfo.InvariantCulture) : settings.Port * (isShared ? 1 : 0);
        if (!Environment.IsPrivilegedProcess)
        {
            var reason = open > 0 ? $" and to let computers in private networks reach TCP port {open} through Windows Firewall" : string.Empty;
            await output.WriteLineAsync($"Windows asks for the rights of an administrator now, to install the service{reason}.").ConfigureAwait(false);

            // An administrator with another account may confirm, so the user is named here.
            var result = await Elevation.RunAsync($"install {user.Value} {open}", output).ConfigureAwait(false);
            if (result != 0)
            {
                return result;
            }

            await SayInstalledAsync(user, output).ConfigureAwait(false);
        }
        else
        {
            await InstallAsync(user, open, output).ConfigureAwait(false);
            await SayInstalledAsync(user, output).ConfigureAwait(false);
        }

        if (isShared)
        {
            await FirewallCommand.ShowAsync(settings, output).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> UninstallAsync(TextWriter output)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            var result = await Elevation.RunAsync("uninstall", output).ConfigureAwait(false);
            await output.WriteAsync(result == 0 ? RemovedText : string.Empty).ConfigureAwait(false);
            return result;
        }

        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "delete", ServiceName).ConfigureAwait(false);

        // The application keeps its own rule, because it can still run the node.
        await WindowsFirewall.CloseAsync(Path.Combine(ProgramFolder, ProgramName)).ConfigureAwait(false);
        await output.WriteAsync(RemovedText).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Takes back what AgentGrid has added to this computer besides its files. Windows Installer calls this when it removes AgentGrid.</summary>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> CleanUpAsync()
    {
        await WindowsFirewall.CloseAsync(string.Empty).ConfigureAwait(false);
        var folder = Path.Combine(ProgramFolder, Engine.Updates.ProgramFolder.WorkName);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return 0;
    }

    /// <summary>Checks whether the service is there.</summary>
    /// <returns>Whether it is.</returns>
    internal static async Task<bool> IsInstalledAsync() => (await CommandLine.TryRunAsync(Tool, "query", ServiceName).ConfigureAwait(false)).ExitCode == 0;

    /// <summary>Checks whether the agents of the service have the rights of an administrator.</summary>
    /// <returns>Whether they have.</returns>
    internal static async Task<bool> HasRightsAsync()
    {
        var (exitCode, text) = await CommandLine.TryRunAsync(Tool, "qc", ServiceName).ConfigureAwait(false);
        return exitCode == 0 && ReadRights(text, string.Empty);
    }

    /// <summary>Reads from the description of the service whether its agents have the rights of an administrator.</summary>
    /// <param name="description">The description.</param>
    /// <param name="userSid">The user the service must be for, or an empty string for any.</param>
    /// <returns>Whether they have.</returns>
    internal static bool ReadRights(string description, string userSid) => ServiceConfiguration.Read(description, userSid)?.IsAdministrator == true;

    /// <summary>Gives the agents of the service the rights of an administrator, or takes them back. Windows asks the owner once for this.</summary>
    /// <param name="isOn">Whether they get them.</param>
    /// <param name="userSid">The user whose agents the service runs, or an empty string for the current one.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> SetRightsAsync(bool isOn, string userSid, TextWriter output)
    {
        if (!await IsInstalledAsync().ConfigureAwait(false))
        {
            await output.WriteLineAsync("The node is not installed as a service. Run agentgrid-node install first.").ConfigureAwait(false);
            return 1;
        }

        using var current = WindowsIdentity.GetCurrent();
        var user = new SecurityIdentifier(userSid.Length > 0 ? userSid : current.User!.Value);
        var (_, description) = await CommandLine.TryRunAsync(Tool, "qc", ServiceName).ConfigureAwait(false);
        if (ServiceConfiguration.Read(description, user.Value) is null)
        {
            await output.WriteLineAsync("The service runs the agents of another user of this computer. Only that user can change this.").ConfigureAwait(false);
            return 1;
        }

        var result = Environment.IsPrivilegedProcess
            ? await SetRightsAsync(isOn, user).ConfigureAwait(false)
            : await Elevation.RunAsync($"rights {(isOn ? Administrator : "user")} {user.Value}", output).ConfigureAwait(false);
        await output.WriteLineAsync((result == 0, isOn) switch
        {
            (false, _) => "The rights were not changed, or the service did not start again.",
            (_, true) => "Agents work as administrator now, when this user is one. Some programs may still require consent.",
            _ => "Agents have the usual rights of the user again.",
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Shows or changes headless mode for the installed service owner.</summary>
    /// <param name="choice">On, off, or empty for status.</param>
    /// <param name="userSid">The owner or empty for the current user.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success, or when headless mode is on.</returns>
    internal static async Task<int> SetHeadlessAsync(string choice, string userSid, TextWriter output)
    {
        using var current = WindowsIdentity.GetCurrent();
        var user = new SecurityIdentifier(userSid.Length > 0 ? userSid : current.User!.Value);
        var (exitCode, description) = await CommandLine.TryRunAsync(Tool, "qc", ServiceName).ConfigureAwait(false);
        if (exitCode != 0)
        {
            await output.WriteLineAsync("The node is not installed as a service. Run agentgrid-node install first.").ConfigureAwait(false);
            return 1;
        }

        if (ServiceConfiguration.Read(description, user.Value) is not { } options)
        {
            await output.WriteLineAsync("The service runs the agents of another user of this computer. Only that user can change this.").ConfigureAwait(false);
            return 1;
        }

        if (choice.Length == 0)
        {
            await output.WriteLineAsync(options.IsHeadless ? "Headless service mode is on." : "Headless service mode is off.").ConfigureAwait(false);
            return options.IsHeadless ? 0 : 1;
        }

        var result = Environment.IsPrivilegedProcess
            ? await ConfigureAsync(options with { IsHeadless = choice == "on" }).ConfigureAwait(false)
            : await Elevation.RunAsync($"headless {choice} {user.Value}", output).ConfigureAwait(false);
        var message = choice == "on"
            ? "Headless service mode is on. The node stays outside interactive sessions, including after sign-in."
            : "Headless service mode is off. The node moves to its owner's session after sign-in when idle.";
        await output.WriteLineAsync(result != 0
            ? "Headless mode was not changed, or the service did not start again."
            : message).ConfigureAwait(false);
        return result;
    }

    /// <summary>Changes the command of the service and starts it again.</summary>
    /// <param name="isOn">Whether agents get the rights of an administrator.</param>
    /// <param name="user">The user whose agents the service runs.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">The service owner changed.</exception>
    private static async Task<int> SetRightsAsync(bool isOn, SecurityIdentifier user)
    {
        var (_, description) = await CommandLine.TryRunAsync(Tool, "qc", ServiceName).ConfigureAwait(false);
        var options = ServiceConfiguration.Read(description, user.Value) ?? throw new InvalidOperationException("The service owner changed. The rights were not changed.");
        return await ConfigureAsync(options with { IsAdministrator = isOn }).ConfigureAwait(false);
    }

    /// <summary>Applies independent service options and restarts the service.</summary>
    /// <param name="options">The owner and options.</param>
    /// <returns>Zero when the service starts.</returns>
    private static async Task<int> ConfigureAsync(ServiceConfiguration options)
    {
        await CommandLine.RunAsync(Tool, "config", ServiceName, "binPath=", options.CreateCommand(Path.Combine(ProgramFolder, ProgramName))).ConfigureAwait(false);
        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        for (var attempt = 0; attempt < StartAttempts; attempt++)
        {
            // The old service needs a moment to end its agents.
            if ((await CommandLine.TryRunAsync(Tool, "start", ServiceName).ConfigureAwait(false)).ExitCode == 0)
            {
                return 0;
            }

            _ = await timer.WaitForNextTickAsync().ConfigureAwait(false);
        }

        return 1;
    }

    /// <summary>Installs and starts the service with the rights of an administrator.</summary>
    /// <param name="user">The user whose agents the service runs.</param>
    /// <param name="port">The port to open in the firewall, or zero.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when the service runs.</returns>
    private static async Task InstallAsync(SecurityIdentifier user, int port, TextWriter output)
    {
        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        var program = await CopyProgramAsync().ConfigureAwait(false);
        var (exitCode, text) = await CommandLine.TryRunAsync(Tool, "qc", ServiceName).ConfigureAwait(false);
        var command = (ServiceConfiguration.Read(text, user.Value) ?? new ServiceConfiguration(user.Value, false, false)).CreateCommand(program);
        await CommandLine.RunAsync(Tool, exitCode == 0 ? "config" : "create", ServiceName, "binPath=", command, "start=", "auto", "DisplayName=", DisplayName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "description", ServiceName, "Runs AI agents for AgentGrid masters.").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000").ConfigureAwait(false);

        // Windows starts the service again after an error that the service has reported itself as well.
        await CommandLine.RunAsync(Tool, "failureflag", ServiceName, "1").ConfigureAwait(false);
        if (port > 0)
        {
            await OpenFirewallAsync(port, output).ConfigureAwait(false);
        }

        await CommandLine.RunAsync(Tool, "start", ServiceName).ConfigureAwait(false);
    }

    /// <summary>Opens the firewall before the service starts when the owner requested shared access. The node is useful without that, so a problem stops nothing.</summary>
    /// <param name="port">The port.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when the firewall knows.</returns>
    private static async Task OpenFirewallAsync(int port, TextWriter output)
    {
        try
        {
            // What the owner has allowed before stays allowed.
            _ = await FirewallCommand.OpenAsync(FirewallCommand.LoadSettings(), port, WindowsFirewall.IsPublic(port), output).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            await output.WriteLineAsync($"The firewall was not changed: {exception.Message}").ConfigureAwait(false);
        }
    }

    /// <summary>Says that the service is there.</summary>
    /// <param name="user">The user whose agents the service runs.</param>
    /// <param name="output">Receives the message.</param>
    /// <returns>A task that ends when it is said.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task SayInstalledAsync(SecurityIdentifier user, TextWriter output) => output.WriteLineAsync(
        $"The node is installed as a Windows service for {user.Translate(typeof(NTAccount)).Value}. It starts with Windows, also before that user signs in.");

    /// <summary>Copies the program, waiting for a stopping service to let go of it.</summary>
    /// <returns>The copy.</returns>
    private static async Task<string> CopyProgramAsync()
    {
        var target = Path.Combine(ProgramFolder, ProgramName);
        if (string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            return target;
        }

        _ = Directory.CreateDirectory(ProgramFolder);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                File.Copy(Environment.ProcessPath!, target, overwrite: true);
                return target;
            }
            catch (Exception exception) when (attempt < CopyAttempts && exception is IOException or UnauthorizedAccessException)
            {
                _ = await timer.WaitForNextTickAsync().ConfigureAwait(false);
            }
        }
    }
}
