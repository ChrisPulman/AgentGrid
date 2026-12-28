// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Records and transcribes one utterance on this computer. Only text leaves the service.</summary>
internal static class LocalDictation
{
    /// <summary>Runs the local audio tools after the user has opted in.</summary>
    /// <param name="started">Signals the first samples.</param>
    /// <param name="transcribing">Signals release of the microphone.</param>
    /// <param name="stop">Requests transcription of the samples so far.</param>
    /// <param name="cancellationToken">Discards the entire operation.</param>
    /// <returns>Text for the prompt.</returns>
    /// <exception cref="InvalidOperationException">A required tool or model is missing.</exception>
    internal static async Task<string> RunAsync(Action started, Action transcribing, CancellationToken stop, CancellationToken cancellationToken)
    {
        var ffmpeg = Find("ffmpeg");
        var (whisper, model) = ResolveModel();
        var audio = await Microphone.RecordAsync(ffmpeg, started, stop, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        transcribing();
        return await TranscribeAsync(whisper, model, audio, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Finds the configured local transcription tools.</summary>
    /// <returns>The executable and local model.</returns>
    /// <exception cref="InvalidOperationException">The model is unavailable.</exception>
    internal static (string Program, string Model) ResolveModel()
    {
        var whisper = Find("whisper-cli");
        var model = Environment.GetEnvironmentVariable("AGENTGRID_WHISPER_MODEL")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentgrid", "ggml-base.bin");
        if (!Path.IsPathFullyQualified(model) || !File.Exists(model))
        {
            throw new InvalidOperationException("Set AGENTGRID_WHISPER_MODEL to the full path of a whisper.cpp model or put ggml-base.bin in .agentgrid in your home folder.");
        }

        return (whisper, model);
    }

    /// <summary>Feeds a WAV stream to whisper.cpp without writing files.</summary>
    /// <param name="program">The local whisper-cli executable.</param>
    /// <param name="model">The model file.</param>
    /// <param name="audio">Little-endian mono PCM.</param>
    /// <param name="cancellationToken">Cancels local inference.</param>
    /// <returns>The words recognized.</returns>
    /// <exception cref="InvalidOperationException">There is no speech or the recognizer fails.</exception>
    internal static async Task<string> TranscribeAsync(string program, string model, byte[] audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (audio.Length < 2 || !audio.AsSpan().ContainsAnyExcept((byte)0))
        {
            throw new InvalidOperationException("No sound detected. Check that the microphone is on and try again.");
        }

        // With stdin as input, recent whisper-cli versions reserve stdout for file output
        // unless a different base name is set. No file output formats are enabled.
        using var process = new Process
        {
            StartInfo = new(program, ["-m", model, "-nt", "-np", "-l", "auto", "-of", "transcript", "-f", "-"])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            },
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        const int TimeoutMinutes = 3;
        timeout.CancelAfter(TimeSpan.FromMinutes(TimeoutMinutes));
        _ = process.Start();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        try
        {
            await using (var input = process.StandardInput.BaseStream)
            {
                await input.WriteAsync(Header(audio.Length), timeout.Token).ConfigureAwait(false);
                await input.WriteAsync(audio, timeout.Token).ConfigureAwait(false);
            }

            var status = await process.WaitForExitStatusAsync(timeout.Token).ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                throw new InvalidOperationException("Transcription failed. Check your whisper-cli installation and model file.");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Transcription timed out. Try a shorter recording or a smaller Whisper model.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }

            await Task.WhenAll(output, errors).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var text = (await output.ConfigureAwait(false)).Trim();
        return text.Length > 0 ? text : throw new InvalidOperationException("No words recognized. Check your microphone and try again.");
    }

    /// <summary>Describes the PCM coming from the capture process.</summary>
    /// <param name="length">The number of bytes of audio.</param>
    /// <returns>The WAV header.</returns>
    internal static byte[] Header(int length)
    {
        const int RiffOverhead = 36;
        const int FormatLength = 16;
        const int SamplesPerSecond = 16_000;
        const short BytesPerSample = 2;
        const short BitsPerSample = 16;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(length + RiffOverhead);
        writer.Write("WAVEfmt "u8);
        writer.Write(FormatLength);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SamplesPerSecond);
        writer.Write(SamplesPerSecond * BytesPerSample);
        writer.Write(BytesPerSample);
        writer.Write(BitsPerSample);
        writer.Write("data"u8);
        writer.Write(length);
        return stream.ToArray();
    }

    /// <summary>Finds tools only when the user wants to dictate.</summary>
    /// <param name="name">The command name.</param>
    /// <returns>The installed program.</returns>
    /// <exception cref="InvalidOperationException">The program is unavailable.</exception>
    internal static string Find(string name) =>
        AgentLocator.FindProgram(name) ?? throw new InvalidOperationException($"Install {name} on this computer and make sure it is on PATH. Restart AgentGrid after changing PATH.");
}
