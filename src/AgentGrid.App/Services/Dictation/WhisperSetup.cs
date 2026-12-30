// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Validates the local recognizer before audio capture.</summary>
internal static class WhisperSetup
{
    /// <summary>Instructions shared by local executable failures.</summary>
    private const string ToolInstructions = "Install whisper.cpp, add whisper-cli to PATH, then run whisper-cli -h successfully. Restart AgentGrid after changing PATH.";

    /// <summary>Resolves the user's explicit model or the default model in the home directory.</summary>
    /// <param name="program">The located executable.</param>
    /// <param name="configuredModel">An optional explicit model path.</param>
    /// <param name="home">The user's home directory.</param>
    /// <returns>The executable and model.</returns>
    /// <exception cref="DictationSetupException">A required setup file is absent.</exception>
    internal static (string Program, string Model) Resolve(string? program, string? configuredModel, string home)
    {
        if (string.IsNullOrWhiteSpace(program))
        {
            throw new DictationSetupException(ToolInstructions);
        }

        var model = configuredModel ?? Path.Combine(home, ".agentgrid", "ggml-base.bin");
        if (!Path.IsPathFullyQualified(model) || !File.Exists(model))
        {
            throw new DictationSetupException(configuredModel is null
                ? $"Download the Whisper model ggml-base.bin and save it in this folder:\n{Path.Combine(home, ".agentgrid")}"
                : "Set AGENTGRID_WHISPER_MODEL to the full path of an existing Whisper model file, then restart AgentGrid.");
        }

        return (program, model);
    }

    /// <summary>Requires a successful, bounded help command before recording.</summary>
    /// <param name="program">The local recognizer.</param>
    /// <param name="cancellationToken">Cancels setup without recording.</param>
    /// <param name="probe">Optional process runner for isolated checks.</param>
    /// <returns>The readiness check.</returns>
    /// <exception cref="DictationSetupException">The recognizer cannot run successfully.</exception>
    internal static async Task CheckAsync(string program, CancellationToken cancellationToken, Func<string, CancellationToken, Task<int>>? probe = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        const int timeoutSeconds = 5;
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            var exitCode = await (probe ?? ProbeAsync)(program, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            if (exitCode != 0)
            {
                throw new DictationSetupException($"whisper-cli -h failed (exit code {exitCode}). {ToolInstructions}");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DictationSetupException($"whisper-cli -h timed out. {ToolInstructions}");
        }
        catch (Exception exception) when ((exception is Win32Exception or IOException or InvalidOperationException) && exception is not DictationSetupException)
        {
            throw new DictationSetupException($"whisper-cli -h could not start. {ToolInstructions}", exception);
        }
    }

    /// <summary>Runs help without a shell or console and drains both output pipes.</summary>
    /// <param name="program">The executable.</param>
    /// <param name="cancellationToken">The bounded process lifetime.</param>
    /// <returns>The process exit code.</returns>
    private static async Task<int> ProbeAsync(string program, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new(program, ["-h"]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true },
        };
        _ = process.Start();
        process.StandardInput.Close();
        try
        {
            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
            var status = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(output, errors).WaitAsync(cancellationToken).ConfigureAwait(false);
            return status.ExitCode;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
