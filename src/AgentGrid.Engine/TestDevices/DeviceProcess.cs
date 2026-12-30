// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Runs a platform tool without a shell, repository working directory or inherited standard input.</summary>
internal static class DeviceProcess
{
    /// <summary>Maximum image or inventory size.</summary>
    private const int MaximumBytes = 12 * 1024 * 1024;

    /// <summary>The standard loopback adb server port.</summary>
    private const int AdbPort = 5037;

    /// <summary>Bounds the lifetime and output of one device tool.</summary>
    /// <param name="executable">Platform tool.</param>
    /// <param name="arguments">Individual arguments.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>Binary standard output.</returns>
    /// <exception cref="IOException">The tool failed or was unavailable.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<byte[]> RunAsync(string executable, string[] arguments, CancellationToken token) => RunCoreAsync(executable, arguments, false, token);

    /// <summary>Queries only this host's adb server, independent of remote-server environment settings.</summary>
    /// <param name="arguments">adb operation arguments.</param>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>The local adb reply.</returns>
    /// <exception cref="IOException">The local adb server or platform tool is unavailable.</exception>
    internal static async Task<byte[]> RunLocalAdbAsync(string[] arguments, CancellationToken token)
    {
        // A running emulator already has a server; discovery must not start a daemon on idle hosts.
        var executable = Resolve("adb");
        const int connectMilliseconds = 200;
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
        probe.CancelAfter(TimeSpan.FromMilliseconds(connectMilliseconds));
        using var connection = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await connection.ConnectAsync(IPAddress.Loopback, AdbPort, probe.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new IOException("No local adb server is available.", error);
        }

        return await RunCoreAsync(executable, ["-H", "127.0.0.1", "-P", "5037", .. arguments], true, token).ConfigureAwait(false);
    }

    /// <summary>Runs one bounded platform operation with an optional local-only adb environment.</summary>
    /// <param name="executable">Platform tool.</param>
    /// <param name="arguments">Individual arguments.</param>
    /// <param name="localAdb">Whether remote adb environment overrides must be removed.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Binary standard output.</returns>
    /// <exception cref="IOException">The tool failed or was unavailable.</exception>
    private static async Task<byte[]> RunCoreAsync(string executable, string[] arguments, bool localAdb, CancellationToken token)
    {
        const int toolSeconds = 15;
        const int simulatorSeconds = 45;
        var seconds = executable == "xcrun" ? simulatorSeconds : toolSeconds;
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
        if (localAdb)
        {
            _ = start.Environment.Remove("ADB_SERVER_SOCKET");
            _ = start.Environment.Remove("ANDROID_ADB_SERVER_ADDRESS");
            _ = start.Environment.Remove("ANDROID_ADB_SERVER_PORT");
        }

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

        if (FindAndroid(name, executable) is { } installed)
        {
            return installed;
        }

        throw new IOException("Install the platform tool and add it to the node PATH.");
    }

    /// <summary>Checks absolute SDK locations when adb is outside the node PATH.</summary>
    /// <param name="name">Platform executable name.</param>
    /// <param name="directory">SDK tool name.</param>
    /// <returns>The first installed SDK tool.</returns>
    private static string? FindAndroid(string name, string directory)
    {
        if (directory is not ("adb" or "emulator"))
        {
            return null;
        }

        directory = directory == "adb" ? "platform-tools" : "emulator";
        const string platform = "Android";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] roots =
        [
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), platform, "Sdk"),
            OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), platform, "android-sdk") : null,
            OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Shared", platform, "android-sdk") : null,
            Path.Combine(home, platform, "Sdk"),
            Path.Combine(home, "Library", platform, "sdk"),
        ];
        foreach (var root in roots)
        {
            if (root is not null && Path.IsPathFullyQualified(root) && File.Exists(Path.Combine(root, directory, name)))
            {
                return Path.Combine(root, directory, name);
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
