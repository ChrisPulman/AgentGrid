// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AgentGrid.App.Services.Machines;

/// <summary>Owns the provider subprocess and its bounded streams.</summary>
internal sealed partial class MachineProvider
{
    /// <summary>Starts the exact executable with one operation argument.</summary>
    /// <param name="executable">Absolute owner-installed file.</param>
    /// <param name="action">Protocol operation.</param>
    /// <param name="json">Infrastructure-only request.</param>
    /// <param name="token">Caller cancellation.</param>
    /// <returns>The bounded UTF-8 reply.</returns>
    /// <exception cref="IOException">The process failed or exceeded its output limit.</exception>
    private static async Task<string> ExchangeAsync(string executable, string action, string json, CancellationToken token)
    {
        const int maximumMinutes = 5;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(maximumMinutes));
        deadline.Token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false, true),
            StandardErrorEncoding = new UTF8Encoding(false, true),
        };
        start.ArgumentList.Add(action);
        using var child = Start(start);
        await using var registration = deadline.Token.UnsafeRegister(static state => Stop((Process)state!), child);
        try
        {
            var output = ReadAsync(child.StandardOutput, true, deadline.Token);
            var error = ReadAsync(child.StandardError, false, deadline.Token);
            var input = WriteAsync(child.StandardInput, json, deadline.Token);
            var exit = child.WaitForExitStatusAsync(deadline.Token);
            await Task.WhenAll(ObserveAsync(output, deadline), ObserveAsync(error, deadline), ObserveAsync(input, deadline), exit).ConfigureAwait(false);
            var status = await exit.ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                throw new IOException("The machine provider command failed. Check its owner-managed diagnostics.");
            }

            return await output.ConfigureAwait(false);
        }
        finally
        {
            Stop(child);
        }
    }

    /// <summary>Cancels the other streams immediately when one operation fails.</summary>
    /// <param name="operation">An input or output task.</param>
    /// <param name="deadline">The shared operation lifetime.</param>
    /// <returns>The observed completion.</returns>
    private static async Task ObserveAsync(Task operation, CancellationTokenSource deadline)
    {
        try
        {
            await operation.ConfigureAwait(false);
        }
        catch
        {
            await deadline.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Starts an executable without handing its input to a command shell.</summary>
    /// <param name="start">Launch configuration.</param>
    /// <returns>The owned process.</returns>
    /// <exception cref="IOException">The program cannot be started.</exception>
    private static Process Start(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start) ?? throw new IOException("The machine provider could not start.");
        }
        catch (Win32Exception error)
        {
            throw new IOException("The machine provider could not start. Select an executable program for this computer.", error);
        }
    }

    /// <summary>Closes stdin after sending exactly one request.</summary>
    /// <param name="writer">Provider input.</param>
    /// <param name="json">The serialized request.</param>
    /// <param name="token">Stops blocked writes.</param>
    /// <returns>The send operation.</returns>
    private static async Task<string> WriteAsync(StreamWriter writer, string json, CancellationToken token)
    {
        await writer.WriteAsync(json.AsMemory(), token).ConfigureAwait(false);
        await writer.FlushAsync(token).ConfigureAwait(false);
        writer.Close();
        return string.Empty;
    }

    /// <summary>Drains a stream while enforcing a finite message size.</summary>
    /// <param name="reader">Provider stream.</param>
    /// <param name="retain">Retain stdout or discard diagnostics.</param>
    /// <param name="token">Stops blocked reads.</param>
    /// <returns>Only retained reply text.</returns>
    /// <exception cref="IOException">The stream exceeds its limit.</exception>
    private static async Task<string> ReadAsync(StreamReader reader, bool retain, CancellationToken token)
    {
        const int bufferSize = 4096;
        var buffer = new char[bufferSize];
        var result = new StringBuilder();
        var length = 0;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            length += count;
            if (length > MaximumMessage)
            {
                throw new IOException("The machine provider exceeded its output limit.");
            }

            if (retain)
            {
                _ = result.Append(buffer, 0, count);
            }
        }

        return result.ToString();
    }

    /// <summary>Stops only the child allocated for this operation.</summary>
    /// <param name="child">The owned provider process.</param>
    private static void Stop(Process child)
    {
        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // The process exited during cancellation.
        }
    }
}
