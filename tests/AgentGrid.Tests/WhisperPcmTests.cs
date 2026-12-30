// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using AgentGrid.App.Services.Dictation;

namespace AgentGrid.Tests;

/// <summary>Verifies streaming microphone conversion without opening an audio device.</summary>
internal sealed class WhisperPcmTests
{
    /// <summary>The Whisper sample rate.</summary>
    private const int OutputRate = 16_000;

    /// <summary>Half amplitude.</summary>
    private const float HalfScale = 0.5F;

    /// <summary>Channels in stereo.</summary>
    private const int Stereo = 2;

    /// <summary>A common device sample rate.</summary>
    private const int DeviceRate = 48_000;

    /// <summary>A second common device sample rate.</summary>
    private const int AlternateRate = 44_100;

    /// <summary>An intentionally unaligned callback frame count.</summary>
    private const int CallbackFrames = 503;

    /// <summary>The PCM16 scaling factor.</summary>
    private const float Scale = 32_768;

    /// <summary>Callback boundaries preserve sample values and the final filter tail.</summary>
    /// <param name="sampleRate">The device sample rate.</param>
    /// <param name="channels">The device channel count.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(DeviceRate, Stereo)]
    [Arguments(AlternateRate, Stereo)]
    [Arguments(DeviceRate, 1)]
    [Arguments(OutputRate, 1)]
    internal async Task PreservesStreamingDuration(int sampleRate, int channels)
    {
        var samples = new float[(sampleRate + 1) * channels];
        for (var index = 0; index < samples.Length; index++)
        {
            samples[index] = MathF.Sin(index / (float)channels) * HalfScale;
        }

        var whole = new WhisperPcm(sampleRate, channels);
        whole.Append(samples);
        var chunked = new WhisperPcm(sampleRate, channels);
        AppendChunks(chunked, samples, channels);
        var audio = chunked.Finish();
        await Assert.That(audio.Length).IsEqualTo((int)((long)(sampleRate + 1) * OutputRate / sampleRate) * sizeof(short));
        await Assert.That(audio.AsSpan().SequenceEqual(whole.Finish())).IsTrue();
        await Assert.That(audio.AsSpan().SequenceEqual(chunked.Finish())).IsTrue();
        await Assert.That(chunked.Full).IsFalse();
        await Assert.That(() => chunked.Append([])).Throws<InvalidOperationException>();
    }

    /// <summary>Downmixing averages channels and saturates PCM16 endpoints.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MixesAndSaturates()
    {
        var converter = new WhisperPcm(OutputRate, Stereo);
        const float overload = 2;
        converter.Append([overload, overload, -overload, -overload, 1, -1, 1, 0]);
        var audio = converter.Finish();
        await Assert.That(BinaryPrimitives.ReadInt16LittleEndian(audio)).IsEqualTo(short.MaxValue);
        await Assert.That(BinaryPrimitives.ReadInt16LittleEndian(audio.AsSpan(sizeof(short)))).IsEqualTo(short.MinValue);
        await Assert.That(BinaryPrimitives.ReadInt16LittleEndian(audio.AsSpan(sizeof(int)))).IsEqualTo((short)0);
        await Assert.That(BinaryPrimitives.ReadInt16LittleEndian(audio.AsSpan(^sizeof(short)..))).IsEqualTo((short)(Scale * HalfScale));
    }

    /// <summary>Oversized callback input is bounded and further callbacks are ignored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BoundsRecording()
    {
        var converter = new WhisperPcm(DeviceRate, Stereo);
        var silence = new float[DeviceRate * Stereo];
        for (var second = 0; second <= VoiceClip.MaximumAudioBytes / (OutputRate * sizeof(short)); second++)
        {
            converter.Append(silence);
        }

        await Assert.That(converter.Full).IsTrue();
        var audio = converter.Finish();
        await Assert.That(audio.Length).IsEqualTo(VoiceClip.MaximumAudioBytes);
        await Assert.That(audio.AsSpan().ContainsAnyExcept((byte)0)).IsFalse();
    }

    /// <summary>Empty input remains empty and incomplete frames are rejected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ValidatesFrames()
    {
        var converter = new WhisperPcm(DeviceRate, Stereo);
        await Assert.That(() => converter.Append([0])).Throws<ArgumentException>();
        converter.Append([]);
        await Assert.That(converter.Finish().Length).IsEqualTo(0);
        await Assert.That(static () => new WhisperPcm(0, 1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(static () => new WhisperPcm(DeviceRate, 0)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Opt-in synthetic speech exercises device rates through the installed Whisper CLI.</summary>
    /// <param name="sampleRate">The simulated device sample rate.</param>
    /// <param name="channels">The simulated device channel count.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(DeviceRate, Stereo)]
    [Arguments(AlternateRate, Stereo)]
    [Arguments(DeviceRate, 1)]
    internal async Task TranscribesSyntheticSpeech(int sampleRate, int channels)
    {
        var path = Environment.GetEnvironmentVariable("AGENTGRID_TEST_SPEECH_WAV");
        if (string.IsNullOrWhiteSpace(path))
        {
            Skip.Test("Set AGENTGRID_TEST_SPEECH_WAV to the synthetic local speech sample.");
            return;
        }

        using var source = await VoiceClip.FromFileAsync(path, CancellationToken.None);
        var converter = new WhisperPcm(sampleRate, channels);
        var frames = (int)((long)source.Audio.Length * sampleRate / (OutputRate * sizeof(short)));
        for (var position = 0; position < frames; position += CallbackFrames)
        {
            var buffer = new float[Math.Min(CallbackFrames, frames - position) * channels];
            for (var index = 0; index < buffer.Length; index++)
            {
                var sourceIndex = (int)((long)(position + (index / channels)) * OutputRate / sampleRate);
                buffer[index] = BinaryPrimitives.ReadInt16LittleEndian(source.Audio.AsSpan(sourceIndex * sizeof(short))) / Scale;
            }

            converter.Append(buffer);
        }

        var audio = converter.Finish();
        await Assert.That(Math.Abs(audio.Length - source.Audio.Length)).IsLessThan(sizeof(short) + 1);
        var (program, model) = LocalDictation.ResolveModel();
        var transcript = await LocalDictation.TranscribeAsync(program, model, audio, CancellationToken.None);
        await Assert.That(transcript.ToLowerInvariant()).Contains("review");
        await Assert.That(transcript.ToLowerInvariant()).Contains("tests");
    }

    /// <summary>Feeds complete interleaved frames in irregular callback chunks.</summary>
    /// <param name="converter">The recording converter.</param>
    /// <param name="samples">The device samples.</param>
    /// <param name="channels">The device channel count.</param>
    private static void AppendChunks(WhisperPcm converter, ReadOnlySpan<float> samples, int channels)
    {
        while (!samples.IsEmpty)
        {
            var count = Math.Min(samples.Length, CallbackFrames * channels);
            converter.Append(samples[..count]);
            samples = samples[count..];
        }
    }
}
