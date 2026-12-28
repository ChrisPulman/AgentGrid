// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Formats C# independently of the project's build and analyzer configuration.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>Formats an editor snapshot, using an isolated SDK folder for C#.</summary>
    /// <param name="relative">The file name for language selection.</param>
    /// <param name="text">The unsaved buffer.</param>
    /// <param name="token">Stops the formatting process.</param>
    /// <returns>Formatted text for review.</returns>
    internal static async Task<string> FormatAsync(string relative, string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.GetExtension(relative).Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return Format(relative, text);
        }

        _ = Encode(text, false);
        var folder = Directory.CreateTempSubdirectory("agentgrid-format-");
        try
        {
            var path = Path.Combine(folder.FullName, "Document.cs");
            var endings = FormattingNewline(text) switch { "\r\n" => "crlf", "\r" => "cr", _ => "lf" };
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".editorconfig"), $"root = true\n[*.cs]\nend_of_line = {endings}\n", token).ConfigureAwait(false);
            await File.WriteAllTextAsync(path, text, token).ConfigureAwait(false);
            await RunFormatterAsync(folder.FullName, token).ConfigureAwait(false);
            return await ReadAsync(folder.FullName, "Document.cs", token).ConfigureAwait(false);
        }
        finally
        {
            await DeleteFormatterFolderAsync(folder).ConfigureAwait(false);
        }
    }

    /// <summary>Allows pending Windows handle closes to finish even when formatting was cancelled.</summary>
    /// <param name="folder">The temporary formatter directory.</param>
    /// <returns>The cleanup operation.</returns>
    internal static async Task DeleteFormatterFolderAsync(DirectoryInfo folder)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int retries = 40;
        const int delayMilliseconds = 50;
        var attempt = 0;
        while (true)
        {
            try
            {
                folder.Delete(recursive: true);
                return;
            }
            catch (IOException error) when (OperatingSystem.IsWindows() && error.HResult == sharingViolation && attempt < retries)
            {
                attempt++;
                await Task.Delay(delayMilliseconds).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Runs a formatter invocation and waits for termination before releasing its working folder.</summary>
    /// <param name="start">The formatter invocation.</param>
    /// <param name="token">Stops formatting.</param>
    /// <returns>The process completion.</returns>
    /// <exception cref="IOException">The SDK is unavailable, failed or timed out.</exception>
    internal static async Task RunFormatterAsync(ProcessStartInfo start, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int deadlineSeconds = 30;
        const int stopSeconds = 10;
        deadline.CancelAfter(TimeSpan.FromSeconds(deadlineSeconds));
        try
        {
            using var group = ProcessGroup.Start(start);
            try
            {
                var status = await group.Process.WaitForExitStatusAsync(deadline.Token).ConfigureAwait(false);
                if (status.ExitCode != 0)
                {
                    throw new IOException("C# formatting failed. Check that a .NET SDK with dotnet format is available.");
                }
            }
            catch (OperationCanceledException)
            {
                group.Stop();
                await group.WaitForStoppedAsync(TimeSpan.FromSeconds(stopSeconds)).ConfigureAwait(false);
                throw;
            }
        }
        catch (Win32Exception error)
        {
            throw new IOException("C# formatting requires the .NET SDK.", error);
        }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested)
        {
            throw new IOException("C# formatting timed out.", error);
        }
    }

    /// <summary>Runs the SDK whitespace formatter without loading a project.</summary>
    /// <param name="folder">The temporary folder containing a single document.</param>
    /// <param name="token">Stops formatting.</param>
    /// <returns>The process completion.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task RunFormatterAsync(string folder, CancellationToken token) =>
        RunFormatterAsync(new ProcessStartInfo("dotnet", "format whitespace . --folder --verbosity quiet") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true }, token);
}
