// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Dictation;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies bounded recording ownership without accessing an audio device.</summary>
internal sealed class VoiceClipTests
{
    /// <summary>The canonical WAV header length.</summary>
    private const int HeaderBytes = 44;

    /// <summary>The width of one PCM16 sample.</summary>
    private const int SampleBytes = 2;

    /// <summary>An incomplete pair of PCM16 samples.</summary>
    private const int IncompleteSamples = 3;

    /// <summary>The RIFF size field offset.</summary>
    private const int RiffSizeOffset = 4;

    /// <summary>The channel count field offset.</summary>
    private const int ChannelsOffset = 22;

    /// <summary>The sample rate field offset.</summary>
    private const int RateOffset = 24;

    /// <summary>The bit depth field offset.</summary>
    private const int DepthOffset = 34;

    /// <summary>The data chunk size field offset.</summary>
    private const int DataSizeOffset = 40;

    /// <summary>Retains PCM and produces a WAV that is removed and cleared on disposal.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnsRecording()
    {
        var samples = "abcd"u8.ToArray();
        var clip = new VoiceClip(samples);
        var path = clip.Path;
        var file = await File.ReadAllBytesAsync(path);
        await Assert.That(file.AsSpan(0, HeaderBytes).SequenceEqual(LocalDictation.Header(samples.Length))).IsTrue();
        await Assert.That(file.AsSpan(HeaderBytes).SequenceEqual(samples)).IsTrue();
        await Assert.That(clip.Description).Contains("seconds");
        await Assert.That(clip.Description).Contains("KB");
        clip.Dispose();
        clip.Dispose();
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(Directory.Exists(Path.GetDirectoryName(path)!)).IsFalse();
        await Assert.That(Array.TrueForAll(samples, static value => value == 0)).IsTrue();
        await Assert.That(clip.Audio.Length).IsEqualTo(0);
    }

    /// <summary>Imports samples to an independent file and preserves the source.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ImportsWithoutOwningSource()
    {
        using var folder = new TestFolder();
        var source = Path.Combine(folder.Path, "source.wav");
        var samples = "abcd"u8.ToArray();
        await File.WriteAllBytesAsync(source, [.. LocalDictation.Header(samples.Length), .. samples]);
        using (var clip = await VoiceClip.FromFileAsync(source, CancellationToken.None))
        {
            await Assert.That(clip.Audio.AsSpan().SequenceEqual(samples)).IsTrue();
            await Assert.That(clip.Path == source).IsFalse();
        }

        await Assert.That(File.Exists(source)).IsTrue();
    }

    /// <summary>Rejects missing samples, incomplete samples, and recordings exceeding capture bounds.</summary>
    /// <param name="length">The invalid PCM size.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(IncompleteSamples)]
    [Arguments(VoiceClip.MaximumAudioBytes + SampleBytes)]
    internal async Task RejectsInvalidPcm(int length) =>
        await Assert.That(() => new VoiceClip(new byte[length])).Throws<ArgumentException>();

    /// <summary>Rejects unsupported audio and malformed container length fields.</summary>
    /// <param name="offset">The header byte to corrupt.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(RiffSizeOffset)]
    [Arguments(ChannelsOffset)]
    [Arguments(RateOffset)]
    [Arguments(DepthOffset)]
    [Arguments(DataSizeOffset)]
    internal async Task RejectsMalformedWave(int offset)
    {
        using var folder = new TestFolder();
        var source = Path.Combine(folder.Path, "invalid.wav");
        byte[] file = [.. LocalDictation.Header(SampleBytes), .. "ab"u8];
        file[offset] ^= 1;
        await File.WriteAllBytesAsync(source, file);
        await Assert.That(() => VoiceClip.FromFileAsync(source, CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Cancellation prevents opening the source or creating a temporary attachment.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(() => VoiceClip.FromFileAsync("missing.wav", cancellation.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Disposal removes only its recording and tolerates unrelated files in the directory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LeavesUnownedFiles()
    {
        var clip = new VoiceClip("ab"u8.ToArray());
        var directory = Path.GetDirectoryName(clip.Path)!;
        var other = Path.Combine(directory, "unowned.txt");
        try
        {
            await File.WriteAllTextAsync(other, "retained");
            clip.Dispose();
            await Assert.That(File.Exists(clip.Path)).IsFalse();
            await Assert.That(File.Exists(other)).IsTrue();
            await Assert.That(clip.Audio.Length).IsEqualTo(0);
        }
        finally
        {
            File.Delete(other);
            clip.Dispose();
        }
    }
}
