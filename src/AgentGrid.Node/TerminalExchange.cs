// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Preserves raw terminal input and polls the authorized read operation.</summary>
internal static class TerminalExchange
{
    /// <summary>The maximum UTF-8 bytes sent by one CLI input operation.</summary>
    private const int MaximumInputBytes = 16 * 1024;

    /// <summary>The read polling interval in milliseconds.</summary>
    private const int PollMilliseconds = 100;

    /// <summary>Executes a single operation or waits for incremental output.</summary>
    /// <param name="options">The validated command.</param>
    /// <param name="input">The explicit stdin source.</param>
    /// <param name="call">The authenticated host call.</param>
    /// <param name="cancellationToken">Stops reading and polling.</param>
    /// <returns>The final host reply.</returns>
    /// <exception cref="ArgumentException">Stdin exceeds the input limit or is empty.</exception>
    internal static async Task<TerminalReply> RunAsync(
        TerminalOptions options,
        TextReader input,
        Func<TerminalRequest, CancellationToken, Task<TerminalReply>> call,
        CancellationToken cancellationToken)
    {
        var request = options.Request;
        if (options.UsesStdin)
        {
            request = request with { Input = await ReadInputAsync(input, cancellationToken).ConfigureAwait(false) };
        }

        while (true)
        {
            var reply = await call(request, cancellationToken).ConfigureAwait(false);
            if (!options.Waits || reply.Error.Length > 0 || reply.Output.Length > 0 || reply.Closed || reply.Truncated)
            {
                return reply;
            }

            request = request with { Cursor = reply.Cursor };
            await Task.Delay(PollMilliseconds, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Enforces the UTF-8 input limit while retaining carriage returns and control keys.</summary>
    /// <param name="text">The raw input.</param>
    /// <exception cref="ArgumentException">The input exceeds the supported size.</exception>
    internal static void ValidateInput(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaximumInputBytes)
        {
            throw new ArgumentException("Terminal input exceeds 16 KiB. Split it into explicitly sequenced sends.");
        }
    }

    /// <summary>Reads bounded raw input without normalizing line endings.</summary>
    /// <param name="input">The explicit stdin source.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The raw text.</returns>
    /// <exception cref="ArgumentException">The input is empty or exceeds the size limit.</exception>
    private static async Task<string> ReadInputAsync(TextReader input, CancellationToken cancellationToken)
    {
        var buffer = new char[MaximumInputBytes + 1];
        var used = 0;
        while (used < buffer.Length)
        {
            var read = await input.ReadAsync(buffer.AsMemory(used), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            used += read;
        }

        var text = new string(buffer, 0, used);
        if (text.Length == 0)
        {
            throw new ArgumentException("Terminal stdin is empty. Supply the raw input to send.");
        }

        ValidateInput(text);
        return text;
    }
}
