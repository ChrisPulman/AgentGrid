// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security;

namespace AgentGrid.Node.Service;

/// <summary>Installs the node as a launchd agent, so that it can use the accounts in the user's keychain.</summary>
internal static class LaunchdInstaller
{
    /// <summary>The name of the agent.</summary>
    private const string Label = "com.chrispulman.agentgrid.node";

    /// <summary>The service tool.</summary>
    private const string Tool = "launchctl";

    /// <summary>Gets the property list.</summary>
    private static string ListPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library",
        "LaunchAgents",
        $"{Label}.plist");

    /// <summary>Installs and starts the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(TextWriter output)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(ListPath)!);
        await File.WriteAllTextAsync(ListPath, CreateList(Environment.ProcessPath!, Environment.GetEnvironmentVariable("PATH")!)).ConfigureAwait(false);
        var domain = await GetDomainAsync().ConfigureAwait(false);
        _ = await CommandLine.TryRunAsync(Tool, "bootout", $"{domain}/{Label}").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "bootstrap", domain, ListPath).ConfigureAwait(false);
        await output.WriteLineAsync("The node is installed and running. It runs while you are signed in to this Mac.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> UninstallAsync(TextWriter output)
    {
        var domain = await GetDomainAsync().ConfigureAwait(false);
        _ = await CommandLine.TryRunAsync(Tool, "bootout", $"{domain}/{Label}").ConfigureAwait(false);
        File.Delete(ListPath);
        await output.WriteLineAsync("The node service is removed. Its settings are kept.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Checks whether the node starts when the user signs in.</summary>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsInstalled() => File.Exists(ListPath);

    /// <summary>Writes the property list.</summary>
    /// <param name="program">The node program.</param>
    /// <param name="searchPath">The search path to keep, because services get a shorter one that hides agents.</param>
    /// <returns>The property list.</returns>
    internal static string CreateList(string program, string searchPath) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{Label}</string>
            <key>ProgramArguments</key>
            <array>
                <string>{SecurityElement.Escape(program)}</string>
                <string>run</string>
                <string>{NodeRunner.Wait}</string>
            </array>
            <key>EnvironmentVariables</key>
            <dict>
                <key>PATH</key>
                <string>{SecurityElement.Escape(searchPath)}</string>
            </dict>
            <key>RunAtLoad</key>
            <true/>
            <key>KeepAlive</key>
            <dict>
                <key>SuccessfulExit</key>
                <false/>
            </dict>
            <key>ProcessType</key>
            <string>Standard</string>
        </dict>
        </plist>

        """;

    /// <summary>Finds the launchd domain of the current user.</summary>
    /// <returns>The domain.</returns>
    private static async Task<string> GetDomainAsync()
    {
        var (_, id) = await CommandLine.TryRunAsync("id", "-u").ConfigureAwait(false);
        return $"gui/{id}";
    }
}
