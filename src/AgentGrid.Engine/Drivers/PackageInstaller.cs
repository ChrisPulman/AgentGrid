// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs the installer of an agent's maker without asking questions.</summary>
internal static class PackageInstaller
{
    /// <summary>The largest script to accept.</summary>
    private const int MaxSize = 4 * 1024 * 1024;

    /// <summary>The most characters of a failed installer's words to show.</summary>
    private const int MaxWords = 600;

    /// <summary>How long an installer may take.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(15);

    /// <summary>Loads the scripts. It sends nothing about this machine.</summary>
    private static readonly HttpClient _client = new() { Timeout = TimeSpan.FromMinutes(1), MaxResponseContentBufferSize = MaxSize };

    /// <summary>Installs an agent for the current user.</summary>
    /// <param name="package">The agent.</param>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>A task that ends when the agent is installed.</returns>
    /// <exception cref="IOException">The installer cannot be loaded or started, or it failed.</exception>
    internal static async Task InstallAsync(AgentPackage package, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                await RunAsync(package.WingetId.Length > 0 ? CreatePackageStart(package.WingetId) : CreateScriptStart(package.WindowsScript), string.Empty, limit.Token).ConfigureAwait(false);
                return;
            }

            // The whole script is here before its first line runs, so a lost connection never leaves half an installation.
            var script = await _client.GetStringAsync(new Uri(package.UnixScript), limit.Token).ConfigureAwait(false);
            await RunAsync(new(File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh", ["-s"]), script, limit.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or Win32Exception)
        {
            throw new IOException($"The installer cannot be started. {exception.Message}", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The installer took too long. It may be waiting for an answer on that computer.", exception);
        }
    }

    /// <summary>Describes how to start the package manager of Windows.</summary>
    /// <param name="id">The package.</param>
    /// <returns>The program and its arguments.</returns>
    internal static ProcessStartInfo CreatePackageStart(string id) => new(
        AgentLocator.FindProgram("winget") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe"),
        ["install", "--id", id, "--exact", "--source", "winget", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"]);

    /// <summary>Runs an installer.</summary>
    /// <param name="start">The program and its arguments.</param>
    /// <param name="input">What the program reads.</param>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>A task that ends with the installer.</returns>
    /// <exception cref="IOException">The installer failed.</exception>
    internal static async Task RunAsync(ProcessStartInfo start, string input, CancellationToken cancellationToken)
    {
        start.CreateNoWindow = true;
        start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var result = await ToolProcess.RunAsync(start, cancellationToken, input).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return;
        }

        var words = $"{result.Output}\n{result.Problem}".Trim();
        throw new IOException($"The installer failed. {words[Math.Max(0, words.Length - MaxWords)..]}");
    }

    /// <summary>Describes how to run a script for Windows. Some makers offer nothing else.</summary>
    /// <param name="address">The script.</param>
    /// <returns>The program and its arguments.</returns>
    private static ProcessStartInfo CreateScriptStart(string address) => new(
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", $"$ErrorActionPreference = 'Stop'; irm {address} | iex"]);
}
