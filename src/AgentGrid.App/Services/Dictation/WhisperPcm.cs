// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using HyperCodecs;
using HyperCodecs.Audio;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Streams device frames into bounded mono 16 kHz PCM16 for Whisper.</summary>
internal sealed class WhisperPcm
{
    /// <summary>The Whisper sample rate.</summary>
    private const int OutputRate = 16_000;

    /// <summary>The number of source frames processed at once.</summary>
    private const int BatchFrames = 2048;

    /// <summary>The silence needed to drain the resampling filter.</summary>
    private const int FlushFrames = 128;

    /// <summary>The stereo sample count and PCM16 byte width.</summary>
    private const int PairWidth = 2;

    /// <summary>The PCM16 scaling factor.</summary>
    private const float Scale = 32_768;

    /// <summary>The device sample rate.</summary>
    private readonly int _sampleRate;

    /// <summary>The device channel count.</summary>
    private readonly int _channels;

    /// <summary>The maximum source frames for the recording duration.</summary>
    private readonly long _maximumFrames;

    /// <summary>The stateful managed resampler, which emits stereo.</summary>
    private readonly AudioResampler _resampler;

    /// <summary>The bounded reusable stereo conversion buffer.</summary>
    private readonly PcmBuffer _converted = new();

    /// <summary>The bounded PCM recording.</summary>
    private readonly byte[] _audio = new byte[VoiceClip.MaximumAudioBytes];

    /// <summary>The source frames accepted so far.</summary>
    private long _frames;

    /// <summary>The PCM bytes written so far.</summary>
    private int _written;

    /// <summary>Whether the filter has already been drained.</summary>
    private bool _finished;

    /// <summary>Initializes a new instance of the <see cref="WhisperPcm"/> class.</summary>
    /// <param name="sampleRate">The device sample rate.</param>
    /// <param name="channels">The interleaved channel count.</param>
    internal WhisperPcm(int sampleRate, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        _sampleRate = sampleRate;
        _channels = channels;
        _maximumFrames = (long)VoiceClip.MaximumAudioBytes / PairWidth * sampleRate / OutputRate;
        _resampler = new(sampleRate, channels, OutputRate);
    }

    /// <summary>Gets a value indicating whether the recording duration limit was reached.</summary>
    internal bool Full => _frames >= _maximumFrames;

    /// <summary>Appends complete interleaved frames without retaining the device buffer.</summary>
    /// <param name="interleaved">Complete device frames.</param>
    /// <exception cref="ArgumentException">A frame is incomplete.</exception>
    /// <exception cref="InvalidOperationException">The recording has finished.</exception>
    internal void Append(ReadOnlySpan<float> interleaved)
    {
        if (_finished)
        {
            throw new InvalidOperationException("The recording has already finished.");
        }

        if (interleaved.Length % _channels != 0)
        {
            throw new ArgumentException("Provide complete interleaved audio frames.", nameof(interleaved));
        }

        var remaining = (int)Math.Min(interleaved.Length / _channels, _maximumFrames - _frames);
        while (remaining > 0)
        {
            var frames = Math.Min(remaining, BatchFrames);
            var samples = frames * _channels;
            _frames += frames;
            _resampler.Process(interleaved[..samples], _converted);
            Drain();
            interleaved = interleaved[samples..];
            remaining -= frames;
        }
    }

    /// <summary>Clears temporary PCM storage after capture, including on cancellation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Clear() => Array.Clear(_audio);

    /// <summary>Drains the filter and returns precisely the accepted duration of PCM.</summary>
    /// <returns>Independent mono PCM16 bytes, bounded to the recording limit.</returns>
    internal byte[] Finish()
    {
        if (!_finished)
        {
            _finished = true;
            if (_frames > 0)
            {
                _resampler.Process(new float[FlushFrames * _channels], _converted);
                Drain();
            }
        }

        return _audio.AsSpan(0, _written).ToArray();
    }

    /// <summary>Downmixes each converted stereo frame and releases the reusable float buffer.</summary>
    private void Drain()
    {
        var target = (int)Math.Min(_frames * OutputRate / _sampleRate * PairWidth, VoiceClip.MaximumAudioBytes);
        var count = Math.Min(_converted.Count, target - _written);
        var samples = _converted.Samples;
        for (var index = 0; index < count; index += PairWidth)
        {
            var sample = ((samples[index] + samples[index + 1]) / PairWidth) * Scale;
            var value = float.IsNaN(sample) ? 0 : (short)Math.Clamp(MathF.Round(sample), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(_audio.AsSpan(_written, PairWidth), (short)value);
            _written += PairWidth;
        }

        _converted.Clear();
    }
}
