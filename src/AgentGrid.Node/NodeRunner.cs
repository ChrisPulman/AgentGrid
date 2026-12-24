// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Runs the node until the terminal or service manager ends it.</summary>
internal static class NodeRunner
{
    /// <summary>Says that the user of the node is not signed in to Windows.</summary>
    internal const string Away = "away";

    /// <summary>How often to look whether the user has signed in.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>Runs the node.</summary>
    /// <param name="isAway">Whether the user is not signed in to Windows.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(bool isAway, TextWriter output)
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
        await (isAway && OperatingSystem.IsWindows() ? RunUntilSignInAsync(host, stop.Token) : host.RunUntilAsync(stop.Token)).ConfigureAwait(false);
        return 0;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }
    }

    /// <summary>Waits until the node is told to stop, or until its user has signed in and it is idle. The service then starts it in the user's session.</summary>
    /// <param name="host">The node.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that fails when the node can no longer serve.</returns>
    [SupportedOSPlatform("windows")]
    private static async Task RunUntilSignInAsync(NodeHost host, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && !(host.IsIdle && SignInSignal.IsSet()))
        {
            using var look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            look.CancelAfter(Interval);
            await host.RunUntilAsync(look.Token).ConfigureAwait(false);
        }
    }
}
