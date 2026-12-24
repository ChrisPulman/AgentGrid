// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace AgentGrid.Node.Service;

/// <summary>Runs the operating system's service tools.</summary>
internal static class CommandLine
{
    /// <summary>Runs a tool and requires it to succeed.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>A task that ends with the tool.</returns>
    /// <exception cref="InvalidOperationException">The tool failed.</exception>
    internal static async Task RunAsync(string tool, params string[] arguments)
    {
        var (exitCode, text) = await TryRunAsync(tool, arguments).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"{tool} {string.Join(' ', arguments)} failed: {text}");
        }
    }

    /// <summary>Runs a tool.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The exit code and what the tool wrote.</returns>
    internal static async Task<(int ExitCode, string Text)> TryRunAsync(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool, arguments) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        var result = await Process.RunAndCaptureTextAsync(start).ConfigureAwait(false);
        return (result.ExitStatus.ExitCode, (result.StandardError + result.StandardOutput).Trim());
    }
}
