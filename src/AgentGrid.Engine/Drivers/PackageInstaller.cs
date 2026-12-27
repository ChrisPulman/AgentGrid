// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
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
                _ = await RunAsync(package.WingetId.Length > 0 ? CreatePackageStart(package.WingetId) : CreateScriptStart(package.WindowsScript), string.Empty, limit.Token).ConfigureAwait(false);
                return;
            }

            // The whole script is here before its first line runs, so a lost connection never leaves half an installation.
            var script = await _client.GetStringAsync(new Uri(package.UnixScript), limit.Token).ConfigureAwait(false);
            _ = await RunAsync(new(File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh", ["-s"]), script, limit.Token).ConfigureAwait(false);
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

    /// <summary>Installs a newer version of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="update">The newer version.</param>
    /// <param name="cancellationToken">Stops the updater.</param>
    /// <returns>What the updater wrote at last.</returns>
    /// <exception cref="IOException">The updater cannot be started, or it failed.</exception>
    internal static async Task<string> UpdateAsync(AgentSpec agent, AgentUpdate update, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        var start = new ProcessStartInfo(update.Program, update.Arguments.Split(' '));
        foreach (var (name, value) in agent.Environment)
        {
            start.Environment[name] = value;
        }

        try
        {
            return await RunAsync(start, string.Empty, limit.Token).ConfigureAwait(false);
        }
        catch (Win32Exception exception)
        {
            throw new IOException($"The updater cannot be started. {exception.Message}", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The updater took too long. It may be waiting for an answer on that computer.", exception);
        }
    }

    /// <summary>Loads a small text.</summary>
    /// <param name="address">Where it is.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string> LoadAsync(Uri address, CancellationToken cancellationToken) => _client.GetStringAsync(address, cancellationToken);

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
    /// <returns>What the installer wrote at last.</returns>
    /// <exception cref="IOException">The installer failed.</exception>
    internal static async Task<string> RunAsync(ProcessStartInfo start, string input, CancellationToken cancellationToken)
    {
        start.CreateNoWindow = true;
        start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        AgentProcess.AvoidPrompts(start);
        var result = await ToolProcess.RunAsync(start, cancellationToken, input).ConfigureAwait(false);
        var words = $"{result.Output}\n{result.Problem}".Trim();
        words = words[Math.Max(0, words.Length - MaxWords)..];
        return result.IsSuccess ? words : throw new IOException($"The installer failed. {words}");
    }

    /// <summary>Describes how to run a script for Windows. Some makers offer nothing else.</summary>
    /// <param name="address">The script.</param>
    /// <returns>The program and its arguments.</returns>
    private static ProcessStartInfo CreateScriptStart(string address) => new(
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", $"$ErrorActionPreference = 'Stop'; irm {address} | iex"]);
}
