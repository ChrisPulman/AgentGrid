// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using SDL3;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Captures local microphone audio without creating a recording on disk.</summary>
internal static class Microphone
{
    /// <summary>Maximum silence in the device queue, independent of the sound level.</summary>
    private const int StartupSeconds = 15;

    /// <summary>Maximum duration even when a device delivers fewer samples than expected.</summary>
    private const int MaximumMinutes = 2;

    /// <summary>Frames per transfer from the capture driver.</summary>
    private const int BufferFrames = 2048;

    /// <summary>Gets or sets the input for subsequent recordings on this Master.</summary>
    internal static string Selection { get; set; } = Environment.GetEnvironmentVariable("AGENTGRID_MICROPHONE")?.Trim() ?? string.Empty;

    /// <summary>Lists available sources without starting capture.</summary>
    /// <returns>Input names in system order.</returns>
    internal static string[] Inputs()
    {
        NativeAudio.Initialize();
        return Names(SDL.GetAudioRecordingDevices(out _) ?? []);
    }

    /// <summary>Resolves an explicit choice without silently recording another input.</summary>
    /// <param name="selected">Device name or zero-based index.</param>
    /// <param name="names">Input names.</param>
    /// <returns>The selected position.</returns>
    /// <exception cref="InvalidOperationException">Unavailable device.</exception>
    internal static int Index(string selected, string[] names)
    {
        var index = Array.IndexOf(names, selected);
        if (index >= 0 && index == Array.LastIndexOf(names, selected))
        {
            return index;
        }

        if (int.TryParse(selected, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 0 && number < names.Length)
        {
            return number;
        }

        throw new InvalidOperationException("The selected microphone is unavailable or ambiguous. Choose another input in Audio.");
    }

    /// <summary>Records until stopped, cancelled, or two minutes have elapsed.</summary>
    /// <param name="started">Called once the first audio arrives on a worker thread.</param>
    /// <param name="stop">Stops capture and returns the recording.</param>
    /// <param name="cancellationToken">Cancels capture and discards the recording.</param>
    /// <returns>Raw 16 kHz mono little-endian signed 16-bit PCM audio.</returns>
    internal static async Task<byte[]> RecordAsync(Action started, CancellationToken stop, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(started);
        cancellationToken.ThrowIfCancellationRequested();
        if (stop.IsCancellationRequested)
        {
            return [];
        }

        var selected = await Dispatcher.UIThread.InvokeAsync(static () =>
        {
            NativeAudio.Initialize();
            return Selection;
        });
        return await Task.Run(() => CaptureAsync(selected, started, stop, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads labels for a single enumeration.</summary>
    /// <param name="devices">Input identifiers.</param>
    /// <returns>Names for selection.</returns>
    private static string[] Names(uint[] devices)
    {
        var names = Array.ConvertAll(devices, static id => SDL.GetAudioDeviceName(id) ?? string.Empty);
        var labels = new string[names.Length];
        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            labels[index] = name.Length == 0 || Array.IndexOf(names, name) != Array.LastIndexOf(names, name)
                ? $"{name} (input {devices[index]})"
                : name;
        }

        return labels;
    }

    /// <summary>Captures floating-point frames at the device rate and converts them in bounded chunks.</summary>
    /// <param name="selected">Selection captured on the UI thread.</param>
    /// <param name="started">First samples received.</param>
    /// <param name="stop">Finish and keep the samples.</param>
    /// <param name="cancellationToken">Discard the samples.</param>
    /// <returns>Mono PCM16.</returns>
    /// <exception cref="InvalidOperationException">Unavailable input format.</exception>
    private static async Task<byte[]> CaptureAsync(string selected, Action started, CancellationToken stop, CancellationToken cancellationToken)
    {
        var device = SDL.AudioDeviceDefaultRecording;
        if (selected.Length > 0)
        {
            var devices = SDL.GetAudioRecordingDevices(out _) ?? [];
            device = devices[Index(selected, Names(devices))];
        }

        if (!SDL.GetAudioDeviceFormat(device, out var spec, out _) || spec.Freq <= 0 || spec.Channels <= 0)
        {
            throw new InvalidOperationException("No microphone format available. Check your input device and microphone permissions.");
        }

        spec.Format = SDL.AudioFormat.AudioF32LE;
        const int stereo = 2;
        spec.Channels = Math.Min(spec.Channels, stereo);
        var converter = new WhisperPcm(spec.Freq, spec.Channels);
        var buffer = new byte[BufferFrames * spec.Channels * sizeof(float)];
        cancellationToken.ThrowIfCancellationRequested();
        if (stop.IsCancellationRequested)
        {
            return [];
        }

        using var input = new NativeAudio(device, spec);
        input.Start();
        try
        {
            return await ReadAsync(input, converter, buffer, started, stop, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Array.Clear(buffer);
            converter.Clear();
        }
    }

    /// <summary>Reads complete frames until stopped.</summary>
    /// <param name="input">Opened input.</param>
    /// <param name="converter">Streaming resampler.</param>
    /// <param name="buffer">Transfer buffer.</param>
    /// <param name="started">First audio callback.</param>
    /// <param name="stop">Stop retaining audio.</param>
    /// <param name="cancellationToken">Cancel and discard.</param>
    /// <returns>Mono PCM16.</returns>
    /// <exception cref="InvalidOperationException">Input stopped responding.</exception>
    private static async Task<byte[]> ReadAsync(NativeAudio input, WhisperPcm converter, byte[] buffer, Action started, CancellationToken stop, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.GetTimestamp();
        var lastFrame = TimeSpan.Zero;
        while (!stop.IsCancellationRequested && !converter.Full && Stopwatch.GetElapsedTime(elapsed) < TimeSpan.FromMinutes(MaximumMinutes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = input.Read(buffer);
            if (bytes < 0 || bytes % (buffer.Length / BufferFrames) != 0 || Stopwatch.GetElapsedTime(elapsed) - lastFrame > TimeSpan.FromSeconds(StartupSeconds))
            {
                throw new InvalidOperationException("The microphone stopped responding. Check the input device and permissions.");
            }

            if (bytes == 0)
            {
                await Task.Delay(NativeAudio.PollMilliseconds, cancellationToken).ConfigureAwait(false);
                continue;
            }

            converter.Append(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, bytes)));
            if (lastFrame == TimeSpan.Zero)
            {
                started();
            }

            lastFrame = Stopwatch.GetElapsedTime(elapsed);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return lastFrame == TimeSpan.Zero ? [] : converter.Finish();
    }
}
