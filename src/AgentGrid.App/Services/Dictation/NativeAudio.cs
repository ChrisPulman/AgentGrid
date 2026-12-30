// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Microsoft.Win32.SafeHandles;
using SDL3;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Owns a single SDL device stream. Initialization is confined to the Master UI thread.</summary>
internal sealed class NativeAudio : SafeHandleZeroOrMinusOneIsInvalid
{
    /// <summary>Delay between audio queue checks.</summary>
    internal const int PollMilliseconds = 10;

    /// <summary>Whisper sample rate.</summary>
    private const int Rate = 16_000;

    /// <summary>Additional time allowed for output device latency.</summary>
    private const int GraceSeconds = 5;

    /// <summary>Allow both halves of the hardware buffer to drain.</summary>
    private const double BufferCount = 2;

    /// <summary>Initializes a new instance of the <see cref="NativeAudio"/> class.</summary>
    /// <param name="device">Physical or system default device.</param>
    /// <param name="spec">Application side audio format.</param>
    /// <exception cref="InvalidOperationException">Device unavailable.</exception>
    internal NativeAudio(uint device, SDL.AudioSpec spec)
        : base(true)
    {
        SetHandle(SDL.OpenAudioDeviceStream(device, in spec, null, 0));
        if (IsInvalid)
        {
            throw new InvalidOperationException("Cannot open the audio device. Check your selected device and system permissions.");
        }
    }

    /// <summary>Initializes the native driver without opening the microphone.</summary>
    /// <exception cref="InvalidOperationException">No audio driver is available.</exception>
    internal static void Initialize()
    {
        Dispatcher.UIThread.VerifyAccess();
        try
        {
            if (SDL.WasInit(SDL.InitFlags.Audio) == 0 && !SDL.InitSubSystem(SDL.InitFlags.Audio))
            {
                throw new InvalidOperationException("Audio is unavailable. Check your system sound settings and try again.");
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            throw new InvalidOperationException("The bundled audio library could not load. Repair the AgentGrid installation.", error);
        }
    }

    /// <summary>Plays the in-memory clip through the system output device.</summary>
    /// <param name="audio">Little-endian mono PCM16.</param>
    /// <param name="token">Stop playback or close the dialog.</param>
    /// <returns>Completion after releasing the audio device.</returns>
    internal static async Task PlayAsync(byte[] audio, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Dispatcher.UIThread.InvokeAsync(Initialize);
        await Task.Run(() => PlayCoreAsync(audio, token), token).ConfigureAwait(false);
    }

    /// <summary>Starts delivery after format negotiation.</summary>
    /// <exception cref="InvalidOperationException">Device cannot start.</exception>
    internal void Start()
    {
        if (!SDL.ResumeAudioStreamDevice(handle))
        {
            throw new InvalidOperationException("Cannot start the selected audio device.");
        }
    }

    /// <summary>Reads available microphone data without blocking cancellation.</summary>
    /// <param name="buffer">Destination for native float frames.</param>
    /// <returns>Bytes read.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Read(byte[] buffer) => SDL.GetAudioStreamData(handle, buffer, buffer.Length);

    /// <inheritdoc/>
    protected override bool ReleaseHandle()
    {
        SDL.DestroyAudioStream(handle);
        return true;
    }

    /// <summary>Feeds the native output and waits for the last device buffer to drain.</summary>
    /// <param name="audio">Mono PCM16.</param>
    /// <param name="token">Stop request.</param>
    /// <returns>Playback completion.</returns>
    /// <exception cref="InvalidOperationException">Playback failed.</exception>
    private static async Task PlayCoreAsync(byte[] audio, CancellationToken token)
    {
        using var output = new NativeAudio(SDL.AudioDeviceDefaultPlayback, new() { Format = SDL.AudioFormat.AudioS16LE, Channels = 1, Freq = Rate });
        var stream = output.handle;
        if (!SDL.PutAudioStreamData(stream, audio, audio.Length) || !SDL.FlushAudioStream(stream))
        {
            throw new InvalidOperationException("Could not queue the recording for playback.");
        }

        output.Start();
        var elapsed = Stopwatch.GetTimestamp();
        var timeout = TimeSpan.FromSeconds(((double)audio.Length / (Rate * sizeof(short))) + GraceSeconds);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var queued = SDL.GetAudioStreamQueued(stream);
            if (queued < 0 || Stopwatch.GetElapsedTime(elapsed) > timeout)
            {
                throw new InvalidOperationException("Playback failed. Check your output device.");
            }

            if (queued == 0)
            {
                break;
            }

            await Task.Delay(PollMilliseconds, token).ConfigureAwait(false);
        }

        if (SDL.GetAudioDeviceFormat(SDL.GetAudioStreamDevice(stream), out var spec, out var frames) && spec.Freq > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(BufferCount * frames / spec.Freq), token).ConfigureAwait(false);
        }
    }
}
