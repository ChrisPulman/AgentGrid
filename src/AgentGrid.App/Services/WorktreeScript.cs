// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Runs only a separately reviewed and explicitly approved worktree script.</summary>
internal static class WorktreeScript
{
    /// <summary>The maximum source characters accepted for one script.</summary>
    private const int MaximumScript = 128 * 1_024;

    /// <summary>The maximum retained characters per output stream.</summary>
    private const int MaximumOutput = 64 * 1_024;

    /// <summary>The output read buffer size.</summary>
    private const int BufferSize = 4_096;

    /// <summary>The maximum duration of an approved script.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(1);

    /// <summary>The maximum time allowed for stopped processes to exit.</summary>
    private static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(10);

    /// <summary>Gets the platform shell displayed with the script before approval.</summary>
    internal static string Shell => OperatingSystem.IsWindows() ? "Windows PowerShell" : "/bin/sh";

    /// <summary>Runs the exact approved script in an existing, unlinked local directory.</summary>
    /// <param name="folder">The previously validated local worktree.</param>
    /// <param name="script">The exact text the person reviewed.</param>
    /// <param name="approved">Whether this exact script was explicitly approved.</param>
    /// <param name="token">Stops the script and its process group.</param>
    /// <returns>Bounded plain-text output, including standard error when present.</returns>
    /// <exception cref="InvalidOperationException">Approval is missing or the script is invalid.</exception>
    /// <exception cref="IOException">The folder is unsafe, the process cannot start or the command fails.</exception>
    /// <exception cref="TimeoutException">The script exceeds its time limit.</exception>
    internal static async Task<string> RunAsync(string folder, string script, bool approved, CancellationToken token)
    {
        if (!approved)
        {
            throw new InvalidOperationException("Review and approve the exact script before running it.");
        }

        if (string.IsNullOrWhiteSpace(script) || script.Length > MaximumScript || script.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The approved script is empty, too large or contains a NUL character.");
        }

        token.ThrowIfCancellationRequested();
        var workingDirectory = CheckFolder(folder);
        var start = StartInfo(workingDirectory, script);
        _ = CheckFolder(folder);
        token.ThrowIfCancellationRequested();
        using var group = Start(start);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Deadline);
        await using var cancellation = deadline.Token.Register(group.Stop);
        var output = ReadAsync(group.Process.StandardOutput, deadline.Token);
        var errors = ReadAsync(group.Process.StandardError, deadline.Token);
        try
        {
            var status = await group.Process.WaitForExitStatusAsync(deadline.Token).ConfigureAwait(false);
            var result = Join(await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
            if (status.ExitCode != 0)
            {
                throw new IOException($"The approved script exited with code {status.ExitCode}.{Environment.NewLine}{result}");
            }

            return result;
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The approved script exceeded its one-minute limit and was stopped.", exception);
        }
        finally
        {
            group.Stop();
            await deadline.CancelAsync().ConfigureAwait(false);
            await ((Task)Task.WhenAll(output, errors)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await group.WaitForStoppedAsync(StopDeadline).ConfigureAwait(false);
        }
    }

    /// <summary>Checks the selected directory and rejects linked ancestors.</summary>
    /// <param name="folder">The worktree folder.</param>
    /// <returns>The normalized directory.</returns>
    /// <exception cref="IOException">The folder cannot be used safely.</exception>
    private static string CheckFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            throw new IOException("Choose an existing absolute local worktree folder.");
        }

        CheckFolderSpelling(folder);
        try
        {
            var full = StoragePath.FullName(folder);
            for (var current = new DirectoryInfo(full); current is not null; current = current.Parent)
            {
                if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("The worktree or one of its ancestors is missing or linked.");
                }
            }

            return full;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new IOException("The local worktree could not be checked safely.", exception);
        }
    }

    /// <summary>Rejects traversal components before path normalization.</summary>
    /// <param name="folder">The worktree path spelling.</param>
    /// <exception cref="IOException">The spelling contains a traversal component.</exception>
    private static void CheckFolderSpelling(string folder)
    {
        foreach (var segment in folder.AsSpan().SplitAny("/\\"))
        {
            var part = folder.AsSpan()[segment];
            if (part.SequenceEqual(".".AsSpan()) || part.SequenceEqual("..".AsSpan()))
            {
                throw new IOException("The worktree path cannot contain traversal segments.");
            }
        }
    }

    /// <summary>Creates a shell invocation with the script passed as one argument, never as a file.</summary>
    /// <param name="folder">The checked worktree.</param>
    /// <param name="script">The exact approved text.</param>
    /// <returns>The invocation.</returns>
    private static ProcessStartInfo StartInfo(string folder, string script)
    {
        var windows = OperatingSystem.IsWindows();
        var shell = windows ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe") : "/bin/sh";
        string[] arguments = windows ? ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script] : ["-c", script];
        return new(shell, arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
    }

    /// <summary>Starts the process in an owned group and closes its input.</summary>
    /// <param name="start">The shell invocation.</param>
    /// <returns>The process group.</returns>
    /// <exception cref="IOException">The shell cannot start.</exception>
    private static ProcessGroup Start(ProcessStartInfo start)
    {
        try
        {
            var group = ProcessGroup.Start(start);
            try
            {
                group.Process.StandardInput.Close();
                return group;
            }
            catch
            {
                group.Stop();
                group.Dispose();
                throw;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new IOException("The local script shell could not be started.", exception);
        }
    }

    /// <summary>Drains a stream while retaining only bounded, inert text.</summary>
    /// <param name="reader">The shell stream.</param>
    /// <param name="token">Stops draining.</param>
    /// <returns>The retained output and truncation notice.</returns>
    private static async Task<string> ReadAsync(StreamReader reader, CancellationToken token)
    {
        var result = new StringBuilder();
        var buffer = new char[BufferSize];
        var truncated = false;
        while (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) is var count && count > 0)
        {
            for (var index = 0; index < count; index++)
            {
                var character = buffer[index];
                if (!IsDisplayCharacter(character))
                {
                    continue;
                }

                if (result.Length < MaximumOutput)
                {
                    _ = result.Append(character);
                }
                else
                {
                    truncated = true;
                }
            }
        }

        return truncated ? result.AppendLine().Append("[Output truncated]").ToString() : result.ToString();
    }

    /// <summary>Removes terminal control and directional formatting characters.</summary>
    /// <param name="character">The character.</param>
    /// <returns>Whether it is safe to display as text.</returns>
    private static bool IsDisplayCharacter(char character) => character is '\n' or '\r' or '\t'
        || (!char.IsControl(character) && char.GetUnicodeCategory(character) != UnicodeCategory.Format);

    /// <summary>Combines the independently bounded streams.</summary>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <returns>The output with a label for errors.</returns>
    private static string Join(string output, string error) => error.Length == 0 ? output : $"{output}{Environment.NewLine}Standard error:{Environment.NewLine}{error}";
}
