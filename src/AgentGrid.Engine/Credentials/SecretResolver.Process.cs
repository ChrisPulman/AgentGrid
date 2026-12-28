// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;

namespace AgentGrid.Engine.Credentials;

/// <summary>Contains the bounded CLI execution boundary.</summary>
internal static partial class SecretResolver
{
    /// <summary>The stream read buffer length.</summary>
    private const int BufferLength = 4_096;

    /// <summary>Runs a provider while draining both pipes without retaining stderr.</summary>
    /// <param name="start">The absolute provider invocation.</param>
    /// <param name="token">The bounded cancellation token.</param>
    /// <returns>The bounded standard output.</returns>
    /// <exception cref="InvalidOperationException">The provider failed without safe diagnostic output.</exception>
    private static async Task<string> RunAsync(ProcessStartInfo start, CancellationToken token)
    {
        if (Path.GetFileNameWithoutExtension(start.FileName) == "op"
            && (!start.Environment.TryGetValue("OP_SERVICE_ACCOUNT_TOKEN", out var serviceAccount) || string.IsNullOrWhiteSpace(serviceAccount)))
        {
            throw new InvalidOperationException(FailureMessage);
        }

        using var process = new Process { StartInfo = start };
        if (!process.Start())
        {
            throw new InvalidOperationException(FailureMessage);
        }

        process.StandardInput.Close();
        await using var registration = token.UnsafeRegister(static state => StopProcess((Process)state!), process).ConfigureAwait(false);
        var output = ReadBoundedAsync(process.StandardOutput, true, token);
        var error = ReadBoundedAsync(process.StandardError, false, token);
        try
        {
            await Task.WhenAll(output, error, process.WaitForExitAsync(token)).ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(token).ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                throw new InvalidOperationException(FailureMessage);
            }

            return await output.ConfigureAwait(false);
        }
        finally
        {
            StopProcess(process);
        }
    }

    /// <summary>Reads a bounded pipe, discarding diagnostics without placing them in exceptions.</summary>
    /// <param name="reader">The pipe reader.</param>
    /// <param name="retain">Whether to retain output.</param>
    /// <param name="token">The deadline token.</param>
    /// <returns>The retained text, or an empty string.</returns>
    /// <exception cref="InvalidOperationException">The response exceeded the configured output bound.</exception>
    private static async Task<string> ReadBoundedAsync(StreamReader reader, bool retain, CancellationToken token)
    {
        var buffer = new char[BufferLength];
        var builder = new StringBuilder();
        var total = 0;
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (count == 0)
            {
                return builder.ToString();
            }

            total += count;
            if (total > MaximumOutputLength)
            {
                throw new InvalidOperationException(FailureMessage);
            }

            if (retain)
            {
                _ = builder.Append(buffer, 0, count);
            }
        }
    }

    /// <summary>Stops a provider and its descendants without surfacing native diagnostics.</summary>
    /// <param name="process">The provider process.</param>
    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process has already exited or has not started.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Do not expose native diagnostics through cancellation callbacks.
        }
    }
}
