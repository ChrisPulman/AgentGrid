// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.Node;

/// <summary>Runs the node until the terminal or service manager ends it.</summary>
internal static class NodeRunner
{
    /// <summary>Runs the node.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(TextWriter output)
    {
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        await using var host = NodeHost.TryStart(AgentGridPaths.Node);
        if (host is null)
        {
            await output.WriteLineAsync("The node is already running.").ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"The node is listening on port {host.Endpoint.Port}. Press Ctrl+C to stop.").ConfigureAwait(false);
        await host.RunUntilAsync(stop.Token).ConfigureAwait(false);
        return 0;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }
    }
}
