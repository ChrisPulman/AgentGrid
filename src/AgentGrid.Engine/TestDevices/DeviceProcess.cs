// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Runs a platform tool without a shell, repository working directory or inherited standard input.</summary>
internal static class DeviceProcess
{
    /// <summary>Maximum image or inventory size.</summary>
    private const int MaximumBytes = 12 * 1024 * 1024;

    /// <summary>Bounds the lifetime and output of one device tool.</summary>
    /// <param name="executable">Platform tool.</param>
    /// <param name="arguments">Individual arguments.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>Binary standard output.</returns>
    /// <exception cref="IOException">The tool failed or was unavailable.</exception>
    internal static async Task<byte[]> RunAsync(string executable, string[] arguments, CancellationToken token)
    {
        const int seconds = 15;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        var start = new ProcessStartInfo(Resolve(executable))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start };
        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            _ = process.Start();
            process.StandardInput.Close();
            await using var registration = timeout.Token.UnsafeRegister(static state => Terminate((Process)state!), process);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            var data = await ReadAsync(process.StandardOutput.BaseStream, timeout.Token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(timeout.Token).ConfigureAwait(false);
            return status.ExitCode == 0 ? data : throw new IOException("The platform tool rejected the device operation.");
        }
        catch (Exception error) when (error is Win32Exception or OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new IOException("Device tool unavailable or timed out.", error);
        }
        finally
        {
            Terminate(process);
        }
    }

    /// <summary>Finds tools only in explicit absolute locations.</summary>
    /// <param name="executable">Tool name or installed path.</param>
    /// <returns>Resolved file.</returns>
    /// <exception cref="IOException">Tool not found.</exception>
    private static string Resolve(string executable)
    {
        if (Path.IsPathFullyQualified(executable))
        {
            return executable;
        }

        var name = OperatingSystem.IsWindows() && !Path.HasExtension(executable) ? $"{executable}.exe" : executable;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, name)))
            {
                return Path.Combine(folder, name);
            }
        }

        if (executable == "adb" && FindAndroid(name) is { } installed)
        {
            return installed;
        }

        throw new IOException("Install the platform tool and add it to the node PATH.");
    }

    /// <summary>Checks absolute SDK locations when adb is outside the node PATH.</summary>
    /// <param name="name">Platform executable name.</param>
    /// <returns>The first installed SDK tool.</returns>
    private static string? FindAndroid(string name)
    {
        const string platform = "Android";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] roots =
        [
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), platform, "Sdk"),
            OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), platform, "android-sdk") : null,
            Path.Combine(home, platform, "Sdk"),
            Path.Combine(home, "Library", platform, "sdk"),
        ];
        foreach (var root in roots)
        {
            if (root is not null && Path.IsPathFullyQualified(root) && File.Exists(Path.Combine(root, "platform-tools", name)))
            {
                return Path.Combine(root, "platform-tools", name);
            }
        }

        return null;
    }

    /// <summary>Reads one bounded binary result.</summary>
    /// <param name="stream">Tool output.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Output bytes.</returns>
    /// <exception cref="IOException">The device output exceeded its limit.</exception>
    private static async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
    {
        const int chunk = 65_536;
        var bytes = new byte[chunk];
        await using var result = new MemoryStream();
        while (await stream.ReadAsync(bytes, token).ConfigureAwait(false) is var count && count != 0)
        {
            if (result.Length + count > MaximumBytes)
            {
                throw new IOException("Device output exceeded the frame limit.");
            }

            await result.WriteAsync(bytes.AsMemory(0, count), token).ConfigureAwait(false);
        }

        return result.ToArray();
    }

    /// <summary>Ends any outstanding request when the client disconnects.</summary>
    /// <param name="process">Owned process.</param>
    private static void Terminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // The process failed to start or already exited.
        }
    }
}
