// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Owns a bounded recording and its temporary WAV attachment until released.</summary>
internal sealed class VoiceClip : IDisposable
{
    /// <summary>The capture limit of two minutes of mono 16 kHz PCM16.</summary>
    internal const int MaximumAudioBytes = 16_000 * 2 * 120;

    /// <summary>The maximum WAV container size, including optional metadata.</summary>
    private const int MaximumFileBytes = 4 * 1024 * 1024;

    /// <summary>The bytes in one PCM16 sample.</summary>
    private const int SampleBytes = 2;

    /// <summary>The WAV header size emitted for attachments.</summary>
    private const int HeaderBytes = 44;

    /// <summary>The PCM byte rate.</summary>
    private const double BytesPerSecond = 32_000;

    /// <summary>The bytes in one displayed kilobyte.</summary>
    private const double Kilobyte = 1024;

    /// <summary>The asynchronous source read buffer size.</summary>
    private const int BufferBytes = 4096;

    /// <summary>The RIFF identifier width.</summary>
    private const int IdentifierBytes = 4;

    /// <summary>The chunk header width.</summary>
    private const int ChunkHeaderBytes = 8;

    /// <summary>The RIFF container header width.</summary>
    private const int ContainerHeaderBytes = 12;

    /// <summary>The supported PCM format chunk width.</summary>
    private const int FormatBytes = 16;

    /// <summary>The format payload offset in a canonical WAV header.</summary>
    private const int FormatOffset = 20;

    /// <summary>The private directory created solely for this recording.</summary>
    private readonly string _directory;

    /// <summary>Initializes a new instance of the <see cref="VoiceClip"/> class.</summary>
    /// <param name="audio">Owned mono 16 kHz PCM16 samples, cleared when disposed.</param>
    /// <exception cref="ArgumentException">The recording is empty, incomplete, or too large.</exception>
    /// <exception cref="IOException">The temporary recording cannot be created.</exception>
    internal VoiceClip(byte[] audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        if (audio.Length is < SampleBytes or > MaximumAudioBytes || audio.Length % SampleBytes != 0)
        {
            throw new ArgumentException("Record between one sample and two minutes of mono 16 kHz PCM16 audio.", nameof(audio));
        }

        Audio = audio;
        Description = $"{audio.Length / BytesPerSecond:0.0} seconds · {Math.Ceiling((audio.Length + HeaderBytes) / Kilobyte):N0} KB";
        _directory = Directory.CreateTempSubdirectory("AgentGrid-voice-").FullName;
        Path = System.IO.Path.Combine(_directory, "recording.wav");
        try
        {
            using var stream = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(LocalDictation.Header(audio.Length));
            stream.Write(audio);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets the owned raw samples; disposal clears their contents.</summary>
    internal byte[] Audio { get; private set; }

    /// <summary>Gets the duration and attachment size suitable for display.</summary>
    internal string Description { get; }

    /// <summary>Gets the temporary WAV path owned by this clip.</summary>
    internal string Path { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Array.Clear(Audio);
        Audio = [];
        try
        {
            File.Delete(Path);
            Directory.Delete(_directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Unable to remove temporary voice recording: {0}", exception.Message);
        }
    }

    /// <summary>Imports a bounded WAV without changing or taking ownership of the source file.</summary>
    /// <param name="path">The source WAV.</param>
    /// <param name="cancellationToken">Cancels reading before a clip is created.</param>
    /// <returns>The independently owned temporary recording.</returns>
    /// <exception cref="InvalidDataException">The source is not bounded mono 16 kHz PCM16 WAV.</exception>
    internal static async Task<VoiceClip> FromFileAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, FileOptions.Asynchronous);
        if (stream.Length is < HeaderBytes or > MaximumFileBytes)
        {
            throw new InvalidDataException("Choose a WAV recording of up to two minutes and four MiB.");
        }

        var bytes = new byte[(int)stream.Length];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new(ReadSamples(bytes));
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    /// <summary>Validates RIFF chunk bounds and returns only supported PCM samples.</summary>
    /// <param name="bytes">The bounded WAV container.</param>
    /// <returns>An independent sample buffer.</returns>
    /// <exception cref="InvalidDataException">The WAV structure or audio format is unsupported.</exception>
    private static byte[] ReadSamples(ReadOnlySpan<byte> bytes)
    {
        ValidateContainer(bytes);
        var format = false;
        var dataOffset = 0;
        var dataLength = 0;
        var offset = ContainerHeaderBytes;
        while (offset <= bytes.Length - ChunkHeaderBytes)
        {
            var name = bytes.Slice(offset, IdentifierBytes);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + IdentifierBytes, IdentifierBytes));
            offset += ChunkHeaderBytes;
            if (length > bytes.Length - offset)
            {
                throw new InvalidDataException("The WAV contains an incomplete chunk.");
            }

            var chunk = bytes.Slice(offset, (int)length);
            if (name.SequenceEqual("fmt "u8))
            {
                ValidateFormat(chunk, format);
                format = true;
            }
            else if (name.SequenceEqual("data"u8))
            {
                ValidateData(length, dataOffset);
                dataOffset = offset;
                dataLength = (int)length;
            }

            offset += (int)length + (int)(length % SampleBytes);
        }

        return format && dataOffset != 0 && offset == bytes.Length
            ? bytes.Slice(dataOffset, dataLength).ToArray()
            : throw new InvalidDataException("The WAV is missing valid format or audio data.");
    }

    /// <summary>Checks the RIFF signature and declared container size.</summary>
    /// <param name="bytes">The bounded file.</param>
    /// <exception cref="InvalidDataException">The container is malformed.</exception>
    private static void ValidateContainer(ReadOnlySpan<byte> bytes)
    {
        if (!bytes[..IdentifierBytes].SequenceEqual("RIFF"u8)
            || !bytes.Slice(ChunkHeaderBytes, IdentifierBytes).SequenceEqual("WAVE"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(IdentifierBytes, IdentifierBytes)) != bytes.Length - ChunkHeaderBytes)
        {
            throw new InvalidDataException("Choose a valid PCM WAV recording.");
        }
    }

    /// <summary>Checks the format payload against the capture format.</summary>
    /// <param name="chunk">The format payload.</param>
    /// <param name="duplicate">Whether a format chunk was already seen.</param>
    /// <exception cref="InvalidDataException">The audio format is unsupported.</exception>
    private static void ValidateFormat(ReadOnlySpan<byte> chunk, bool duplicate)
    {
        if (duplicate || chunk.Length < FormatBytes || !chunk[..FormatBytes].SequenceEqual(LocalDictation.Header(0).AsSpan(FormatOffset, FormatBytes)))
        {
            throw new InvalidDataException("Choose mono 16 kHz PCM16 WAV audio.");
        }
    }

    /// <summary>Checks the audio chunk is unique, aligned, and bounded.</summary>
    /// <param name="length">The audio payload size.</param>
    /// <param name="previousOffset">The previous data position, or zero.</param>
    /// <exception cref="InvalidDataException">The audio chunk cannot be imported.</exception>
    private static void ValidateData(uint length, int previousOffset)
    {
        if (previousOffset != 0 || length is < SampleBytes or > MaximumAudioBytes || length % SampleBytes != 0)
        {
            throw new InvalidDataException("Choose one recording of up to two minutes of PCM16 audio.");
        }
    }
}
