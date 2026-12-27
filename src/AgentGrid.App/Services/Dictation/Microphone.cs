// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Captures local microphone audio without creating a recording on disk.</summary>
internal static class Microphone
{
    /// <summary>The maximum size of two minutes of 16 kHz mono signed 16-bit audio.</summary>
    private const int MaximumBytes = 16_000 * 2 * 120;

    /// <summary>The native Windows audio backend.</summary>
    private const string WindowsBackend = "dshow";

    /// <summary>The maximum recording duration in minutes.</summary>
    private const int MaximumMinutes = 2;

    /// <summary>The microphone startup deadline in seconds.</summary>
    private const int StartupSeconds = 15;

    /// <summary>The maximum retained diagnostic character count.</summary>
    private const int MaximumDiagnostics = 16_384;

    /// <summary>Records until stopped, cancelled, or two minutes have elapsed.</summary>
    /// <param name="ffmpeg">The local FFmpeg executable.</param>
    /// <param name="started">Called once the first audio arrives, possibly on a worker thread.</param>
    /// <param name="stop">Stops capture and returns the recording.</param>
    /// <param name="cancellationToken">Cancels capture and discards the recording.</param>
    /// <returns>Raw 16 kHz mono little-endian signed 16-bit PCM audio.</returns>
    /// <exception cref="ArgumentException">The executable is blank.</exception>
    /// <exception cref="ArgumentNullException">The started callback is null.</exception>
    /// <exception cref="InvalidOperationException">Capture cannot start or fails.</exception>
    internal static async Task<byte[]> RecordAsync(string ffmpeg, Action started, CancellationToken stop, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpeg);
        ArgumentNullException.ThrowIfNull(started);
        cancellationToken.ThrowIfCancellationRequested();
        using var duration = new CancellationTokenSource(TimeSpan.FromMinutes(MaximumMinutes));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop, cancellationToken, duration.Token);
        try
        {
            var device = Environment.GetEnvironmentVariable("AGENTGRID_MICROPHONE");
            var backend = SelectBackend();
            if (backend == WindowsBackend && string.IsNullOrWhiteSpace(device))
            {
                device = await FindWindowsDeviceAsync(ffmpeg, lifetime.Token).ConfigureAwait(false);
            }

            lifetime.Token.ThrowIfCancellationRequested();
            using var process = new Process { StartInfo = CaptureInfo(ffmpeg, backend, device) };
            _ = process.Start();
            using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(StartupSeconds));
            await using var registration = lifetime.Token.UnsafeRegister(static state => Kill((Process)state!), process);
            await using var startupRegistration = startup.Token.UnsafeRegister(static state => Kill((Process)state!), process);
            var errors = ReadErrorsAsync(process.StandardError);
            await using var recording = new MemoryStream();
            await CaptureAudioAsync(process, recording, startup, started).ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
            var diagnostic = await errors.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (recording.Length == 0 && stop.IsCancellationRequested)
            {
                return [];
            }

            if (recording.Length == 0 || (!lifetime.IsCancellationRequested && recording.Length < MaximumBytes && status.ExitCode != 0))
            {
                throw Failure(diagnostic);
            }

            return recording.ToArray();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && lifetime.IsCancellationRequested)
        {
            return [];
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("Unable to start FFmpeg. Install a local FFmpeg build with microphone input support and check its executable path.", exception);
        }
    }

    /// <summary>Builds shell-free capture arguments for the selected local backend.</summary>
    /// <param name="ffmpeg">The executable.</param>
    /// <param name="backend">The local input backend.</param>
    /// <param name="device">An optional device name.</param>
    /// <returns>The process configuration.</returns>
    /// <exception cref="ArgumentException">The backend is unsupported.</exception>
    internal static ProcessStartInfo CaptureInfo(string ffmpeg, string backend, string? device)
    {
        var selected = string.IsNullOrWhiteSpace(device) ? "default" : device;
        var input = backend switch
        {
            WindowsBackend => $"audio={selected}",
            "avfoundation" => $":{selected}",
            "pulse" => selected,
            _ => throw new ArgumentException("Unsupported microphone backend.", nameof(backend)),
        };
        return Info(
            ffmpeg,
            ["-hide_banner", "-nostdin", "-loglevel", "error", "-f", backend, "-i", input, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-t", "120", "-f", "s16le", "pipe:1"]);
    }

    /// <summary>Finds the first audio device in DirectShow diagnostics.</summary>
    /// <param name="listing">FFmpeg device diagnostics.</param>
    /// <returns>The first microphone name, or null.</returns>
    internal static string? ParseWindowsDevice(string listing)
    {
        var audioSection = false;
        foreach (var line in listing.Split('\n'))
        {
            if (line.Contains("DirectShow audio devices", StringComparison.Ordinal))
            {
                audioSection = true;
            }
            else if (line.Contains("DirectShow video devices", StringComparison.Ordinal))
            {
                audioSection = false;
            }

            if ((!audioSection && !line.Contains("(audio)", StringComparison.Ordinal)) || line.Contains("Alternative name", StringComparison.Ordinal))
            {
                continue;
            }

            var first = line.IndexOf('"');
            var last = line.LastIndexOf('"');
            if (first >= 0 && last > first)
            {
                return line[(first + 1)..last];
            }
        }

        return null;
    }

    /// <summary>Selects the native microphone backend.</summary>
    /// <returns>The FFmpeg backend name.</returns>
    private static string SelectBackend()
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsBackend;
        }

        return OperatingSystem.IsMacOS() ? "avfoundation" : "pulse";
    }

    /// <summary>Reads bounded audio and always drains the stopped process.</summary>
    /// <param name="process">The running capture.</param>
    /// <param name="recording">The audio destination.</param>
    /// <param name="startup">The first audio deadline.</param>
    /// <param name="started">The first audio callback.</param>
    /// <returns>A task that completes after process cleanup.</returns>
    private static async Task CaptureAudioAsync(Process process, MemoryStream recording, CancellationTokenSource startup, Action started)
    {
        var buffer = new byte[8192];
        try
        {
            while (recording.Length < MaximumBytes)
            {
                var count = await process.StandardOutput.BaseStream.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false);
                if (count == 0)
                {
                    return;
                }

                var first = recording.Length == 0;
                var remaining = Math.Min(count, MaximumBytes - (int)recording.Length);
                await recording.WriteAsync(buffer.AsMemory(0, remaining), CancellationToken.None).ConfigureAwait(false);
                if (!first)
                {
                    continue;
                }

                startup.CancelAfter(Timeout.InfiniteTimeSpan);
                started();
            }
        }
        finally
        {
            Kill(process);
            await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None).ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Enumerates DirectShow microphone names with a bounded wait.</summary>
    /// <param name="ffmpeg">The executable.</param>
    /// <param name="token">The recording lifetime.</param>
    /// <returns>The first microphone name.</returns>
    private static async Task<string> FindWindowsDeviceAsync(string ffmpeg, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(StartupSeconds));
        using var process = new Process { StartInfo = Info(ffmpeg, ["-hide_banner", "-nostdin", "-list_devices", "true", "-f", WindowsBackend, "-i", "dummy"]) };
        _ = process.Start();
        await using var registration = timeout.Token.UnsafeRegister(static state => Kill((Process)state!), process);
        var errors = ReadErrorsAsync(process.StandardError);
        await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None).ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var listing = await errors.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return ParseWindowsDevice(listing) ?? throw Failure(listing);
    }

    /// <summary>Creates a process without a shell or visible console.</summary>
    /// <param name="executable">The executable.</param>
    /// <param name="arguments">Individual arguments.</param>
    /// <returns>The process configuration.</returns>
    private static ProcessStartInfo Info(string executable, string[] arguments) => new(executable, arguments)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };

    /// <summary>Drains diagnostics while retaining only a bounded amount.</summary>
    /// <param name="reader">The diagnostic pipe.</param>
    /// <returns>The beginning of the diagnostics.</returns>
    private static async Task<string> ReadErrorsAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[2048];
        int count;
        while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) != 0)
        {
            _ = text.Append(buffer, 0, Math.Min(count, MaximumDiagnostics - text.Length));
        }

        return text.ToString();
    }

    /// <summary>Stops the local capture process, tolerating an exit race.</summary>
    /// <param name="process">The capture process.</param>
    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between checking and stopping it.
        }
    }

    /// <summary>Creates actionable microphone failure information.</summary>
    /// <param name="diagnostic">The FFmpeg diagnostics.</param>
    /// <returns>The capture error.</returns>
    private static InvalidOperationException Failure(string diagnostic) =>
        diagnostic.Contains("denied", StringComparison.OrdinalIgnoreCase) || diagnostic.Contains("not permitted", StringComparison.OrdinalIgnoreCase)
            ? new("Microphone access was denied. Allow microphone access in your system privacy settings and try again.")
            : new("Could not open the microphone. Check the input device, microphone permissions and FFmpeg audio support. See Dictate setup to choose a different input.");
}
