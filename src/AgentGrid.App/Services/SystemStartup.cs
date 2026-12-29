// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace AgentGrid.App.Services;

/// <summary>Uses the operating system's own ways to start programs.</summary>
internal sealed class SystemStartup : IStartup
{
    /// <summary>The name of the entry of this program.</summary>
    private const string EntryName = "AgentGrid";

    /// <summary>The command of the node program for the rights of agents.</summary>
    private const string Rights = "rights";

    /// <summary>The key with the programs that Windows starts after the sign-in.</summary>
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <inheritdoc/>
    public bool OpensAtSignIn
    {
        get => OperatingSystem.IsWindows() ? ReadRunKey() : File.Exists(FindEntry());
        set
        {
            if (OperatingSystem.IsWindows())
            {
                WriteRunKey(value);
                return;
            }

            var entry = FindEntry();
            if (!value)
            {
                File.Delete(entry);
                return;
            }

            _ = Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
            var program = Environment.ProcessPath!;
            File.WriteAllText(entry, OperatingSystem.IsMacOS() ? CreateAgent(program) : CreateDesktopEntry(program));
        }
    }

    /// <inheritdoc/>
    public async Task<bool> IsNodeOnAsync() => (await NodeProgram.RunAsync("startup").ConfigureAwait(false)).IsDone;

    /// <inheritdoc/>
    public async Task<string> SetNodeAsync(bool isOn) => (await NodeProgram.RunAsync(isOn ? "install" : "uninstall").ConfigureAwait(false)).Text;

    /// <inheritdoc/>
    public async Task<bool> HasRightsAsync() => OperatingSystem.IsWindows() && (await NodeProgram.RunAsync(Rights).ConfigureAwait(false)).IsDone;

    /// <inheritdoc/>
    public async Task<string> SetRightsAsync(bool isOn) => (await NodeProgram.RunAsync(Rights, isOn ? "administrator" : "user").ConfigureAwait(false)).Text;

    /// <inheritdoc/>
    public async Task<bool> IsHeadlessAsync() => OperatingSystem.IsWindows() && (await NodeProgram.RunAsync("headless").ConfigureAwait(false)).IsDone;

    /// <inheritdoc/>
    public async Task<string> SetHeadlessAsync(bool isOn) => (await NodeProgram.RunAsync("headless", isOn ? "on" : "off").ConfigureAwait(false)).Text;

    /// <summary>Writes the entry that opens this program after the sign-in on Linux.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The entry.</returns>
    internal static string CreateDesktopEntry(string program)
    {
        // The entry is read twice, once as a value and once as a command, so a backslash is escaped twice.
        var command = program
            .Replace("\\", @"\\\\", StringComparison.Ordinal)
            .Replace("\"", @"\\""", StringComparison.Ordinal)
            .Replace("$", @"\\$", StringComparison.Ordinal)
            .Replace("`", @"\\`", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);
        return $"[Desktop Entry]\nType=Application\nName={EntryName}\nExec=\"{command}\" {ProgramRestart.Background}\nX-GNOME-Autostart-enabled=true\n";
    }

    /// <summary>Writes the entry that opens this program after the sign-in on a Mac.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The entry.</returns>
    internal static string CreateAgent(string program) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>com.chrispulman.agentgrid</string>
            <key>ProgramArguments</key>
            <array>
                <string>{SecurityElement.Escape(program)}</string>
                <string>{ProgramRestart.Background}</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
        </dict>
        </plist>

        """;

    /// <summary>Finds the file that opens this program after the sign-in.</summary>
    /// <returns>The file.</returns>
    private static string FindEntry() => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "com.chrispulman.agentgrid.plist")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "autostart", "agentgrid.desktop");

    /// <summary>Checks whether Windows opens this program.</summary>
    /// <returns>Whether it does.</returns>
    [SupportedOSPlatform("windows")]
    private static bool ReadRunKey()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(EntryName) is not null;
    }

    /// <summary>Tells Windows whether to open this program.</summary>
    /// <param name="isOn">Whether it opens.</param>
    [SupportedOSPlatform("windows")]
    private static void WriteRunKey(bool isOn)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (isOn)
        {
            key.SetValue(EntryName, $"\"{Environment.ProcessPath}\" {ProgramRestart.Background}");
        }
        else
        {
            key.DeleteValue(EntryName, throwOnMissingValue: false);
        }
    }
}
