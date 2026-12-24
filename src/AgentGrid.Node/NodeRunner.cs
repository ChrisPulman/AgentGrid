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

    /// <summary>Says that a service runs the node. It waits while the desktop application runs the node itself.</summary>
    internal const string Wait = "wait";

    /// <summary>How often to look whether the user has signed in, or whether the desktop application has closed.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>Runs the node.</summary>
    /// <param name="mode">Who runs it: a service with or without its user, or a person in a terminal.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(string mode, TextWriter output)
    {
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        await using var host = await StartAsync(mode is Wait or Away, stop.Token).ConfigureAwait(false);
        if (host is null)
        {
            await output.WriteLineAsync("The node is already running.").ConfigureAwait(false);
            return stop.IsCancellationRequested ? 0 : 1;
        }

        await output.WriteLineAsync($"The node is listening on port {host.Endpoint.Port}. Press Ctrl+C to stop.").ConfigureAwait(false);
        await (mode == Away && OperatingSystem.IsWindows() ? RunUntilSignInAsync(host, stop.Token) : host.RunUntilAsync(stop.Token)).ConfigureAwait(false);
        return 0;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }
    }

    /// <summary>Starts the node.</summary>
    /// <param name="canWait">Whether to wait until another program that runs the node has ended.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The node, or <see langword="null"/> when another program runs it.</returns>
    private static async Task<NodeHost?> StartAsync(bool canWait, CancellationToken cancellationToken)
    {
        var host = NodeHost.TryStart(AgentGridPaths.Node);
        while (host is null && canWait && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            host = NodeHost.TryStart(AgentGridPaths.Node);
        }

        return host;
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
