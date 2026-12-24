// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;

namespace AgentGrid.Engine.Projects;

/// <summary>Runs a program to its end.</summary>
internal static class ToolProcess
{
    /// <summary>How long stopped programs may take to go away.</summary>
    private static readonly TimeSpan _grace = TimeSpan.FromSeconds(5);

    /// <summary>Runs a program and keeps what it writes. When it is cancelled, the programs it has started end as well.</summary>
    /// <param name="start">The program, with redirected output.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <param name="input">What the program reads, when its input is redirected.</param>
    /// <returns>How it ended.</returns>
    /// <exception cref="Win32Exception">The program cannot be started.</exception>
    internal static async Task<GitResult> RunAsync(ProcessStartInfo start, CancellationToken cancellationToken, string input = "")
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var reading = Task.WhenAll(output, errors);
        try
        {
            await WriteAsync(process, start.RedirectStandardInput, input, cancellationToken).ConfigureAwait(false);
            _ = await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
            return new(status.ExitCode, await output.ConfigureAwait(false), (await errors.ConfigureAwait(false)).Trim());
        }
        catch (OperationCanceledException)
        {
            // The output ends when the last program that writes to it is gone. Only then are the files free.
            Stop(process);
            await ((Task)reading.WaitAsync(_grace, CancellationToken.None)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
    }

    /// <summary>Stops a program and everything it has started.</summary>
    /// <param name="process">The program.</param>
    internal static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // The program has already ended.
            Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Gives a program its input.</summary>
    /// <param name="process">The program.</param>
    /// <param name="isNeeded">Whether the program reads from here.</param>
    /// <param name="input">The input.</param>
    /// <param name="cancellationToken">Stops writing.</param>
    /// <returns>A task that ends when the program has everything.</returns>
    private static async Task WriteAsync(Process process, bool isNeeded, string input, CancellationToken cancellationToken)
    {
        if (!isNeeded)
        {
            return;
        }

        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException exception)
        {
            // The program ended before it read everything. How it ended says more.
            Debug.WriteLine(exception.Message);
        }
    }
}
