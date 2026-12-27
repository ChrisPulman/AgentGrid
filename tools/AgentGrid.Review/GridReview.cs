// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AgentGrid.Review;

/// <summary>Runs the installed task CLI with an isolated credential file and no workflow credentials.</summary>
/// <param name="program">Absolute path of the trusted agentgrid-node executable.</param>
/// <param name="installation">Installation approved for review.</param>
/// <param name="folder">Empty workspace on the review host.</param>
/// <param name="config">Path to the review pairing.</param>
internal sealed class GridReview(string program, string installation, string folder, string config)
{
    /// <summary>Time between status reads.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    /// <summary>Submits once and stops the remote task if the review fails or the run is cancelled.</summary>
    /// <param name="prompt">The review prompt.</param>
    /// <param name="token">The runner's cancellation signal.</param>
    /// <returns>The final response from the leader.</returns>
    /// <exception cref="InvalidDataException">The agent did not return a final response.</exception>
    internal async Task<string> AskAsync(string prompt, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("D");
        var complete = false;
        token.ThrowIfCancellationRequested();
        try
        {
            _ = await InvokeAsync("submit", id, prompt, token).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var report = JsonNode.Parse(await InvokeAsync("status", id, null, token).ConfigureAwait(false));
                if ((string?)report?["phase"] != "Completed")
                {
                    continue;
                }

                complete = true;
                return (string?)report["answer"] is { Length: > 0 } answer ? answer : throw new InvalidDataException("Completed task has no answer.");
            }

            throw new InvalidDataException("Missing review response.");
        }
        finally
        {
            if (!complete)
            {
                using var cleanup = new CancellationTokenSource(Interval);
                await CancelAsync(id, cleanup.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Builds a shell-free invocation, with the diff supplied separately over standard input.</summary>
    /// <param name="action">The requested CLI operation.</param>
    /// <param name="id">The task identifier.</param>
    /// <returns>Invocation settings.</returns>
    internal ProcessStartInfo CreateCommand(string action, string id)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "task", action, "--id", id },
        };
        start.Environment.Clear();
        start.Environment["AGENTGRID_TASK_CONFIG"] = config;
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { } runtime && Path.IsPathFullyQualified(runtime))
        {
            start.Environment["DOTNET_ROOT"] = runtime;
        }

        if (OperatingSystem.IsWindows())
        {
            start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar);
        }

        if (action == "submit")
        {
            foreach (var value in new[] { "--installation", installation, "--directory", folder, "--permission", "ReadOnly" })
            {
                start.ArgumentList.Add(value);
            }
        }

        return start;
    }

    /// <summary>Requests cancellation even if the runner is already stopping.</summary>
    /// <param name="id">The stable task identifier.</param>
    /// <param name="token">The cleanup deadline.</param>
    /// <returns>The cancellation request.</returns>
    private async Task CancelAsync(string id, CancellationToken token)
    {
        try
        {
            _ = await InvokeAsync("cancel", id, null, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await Console.Error.WriteLineAsync($"Check the review host for unfinished task {id}.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Rejects failed and approval-blocked jobs without echoing their output into Actions.</summary>
    /// <param name="action">Task command.</param>
    /// <param name="id">Task identifier.</param>
    /// <param name="prompt">Standard input on submit.</param>
    /// <param name="token">Stops the child.</param>
    /// <returns>Structured task output.</returns>
    /// <exception cref="InvalidOperationException">The CLI could not complete the action.</exception>
    private async Task<string> InvokeAsync(string action, string id, string? prompt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var child = Process.Start(CreateCommand(action, id)) ?? throw new InvalidOperationException("The task client could not start.");
        try
        {
            var output = child.StandardOutput.ReadToEndAsync(token);
            var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            if (prompt is not null)
            {
                await child.StandardInput.WriteAsync(prompt.AsMemory(), token).ConfigureAwait(false);
            }

            child.StandardInput.Close();
            var status = await child.WaitForExitStatusAsync(token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            var result = await output.ConfigureAwait(false);
            return status.ExitCode == 0 ? result : throw new InvalidOperationException($"Task {action} failed or needs approval.");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
    }
}
