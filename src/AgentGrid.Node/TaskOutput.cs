// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Writes the stable JSON envelope.</summary>
internal static class TaskOutput
{
    /// <summary>Writes one response line.</summary>
    /// <param name="output">The destination.</param>
    /// <param name="reply">The response.</param>
    /// <param name="cancellationToken">Stops output.</param>
    /// <returns>The output operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task WriteAsync(TextWriter output, TaskReply reply, CancellationToken cancellationToken) =>
        output.WriteLineAsync(JsonSerializer.Serialize(reply, TaskJsonContext.Default.TaskReply).AsMemory(), cancellationToken);
}
