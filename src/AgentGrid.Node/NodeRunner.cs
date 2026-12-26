// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Updates;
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
    /// <returns>Zero on success, or <see cref="Restart.ExitCode"/> when another version is in place.</returns>
    internal static async Task<int> RunAsync(string mode, TextWriter output)
    {
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);

        var code = await TryAsync(mode, new(Restart.Location, TimeProvider.System), output, stop.Token).ConfigureAwait(false);

        // Somebody may have stopped the program while it changed its files. The Windows service still has to hear that a version is ready.
        return code == Restart.ExitCode && stop.IsCancellationRequested && !IsServiced(mode) ? 0 : code;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }
    }

    /// <summary>Waits for the end of the node, and meanwhile checks a version that is new here.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="work">The work of the node.</param>
    /// <returns>A task that ends with the work. It fails when the new version does not work.</returns>
    internal static async Task WatchAsync(ProgramFolder program, Task work)
    {
        using var ending = new CancellationTokenSource();
        var proof = Trial.RunAsync(program, AgentGridPaths.Node, ending.Token);
        if (await Task.WhenAny(work, proof).ConfigureAwait(false) == proof)
        {
            await proof.ConfigureAwait(false);
        }

        await work.ConfigureAwait(false);
        await ending.CancelAsync().ConfigureAwait(false);
        await proof.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Checks whether a service manager runs the node, which starts it again after a problem.</summary>
    /// <param name="mode">Who runs it.</param>
    /// <returns>Whether that is so.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsManaged(string mode) => mode is Wait or Away;

    /// <summary>Checks whether the Windows service runs the node. It looks after the programs itself.</summary>
    /// <param name="mode">Who runs it.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsServiced(string mode) => OperatingSystem.IsWindows() && IsManaged(mode);

    /// <summary>Finishes an update that was interrupted, runs the node, and goes back to the old version when the new one does not work.</summary>
    /// <param name="mode">Who runs it.</param>
    /// <param name="program">The program folder.</param>
    /// <param name="output">Receives messages.</param>
    /// <param name="cancellationToken">Stops the node.</param>
    /// <returns>The exit code.</returns>
    private static async Task<int> TryAsync(string mode, ProgramFolder program, TextWriter output, CancellationToken cancellationToken)
    {
        // Whoever runs the node also looks after its programs. That may be another program at the moment.
        var start = IsServiced(mode) || NodeHost.IsRunning(AgentGridPaths.Node) ? ProgramStart.Normal : await program.BeginAsync().ConfigureAwait(false);
        if (start == ProgramStart.Restart)
        {
            return Restart.ExitCode;
        }

        try
        {
            return await RunAsync(mode, program, output, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (start == ProgramStart.Trial && !IsManaged(mode) && !cancellationToken.IsCancellationRequested && exception is not SocketException)
        {
            // Nobody starts the program again in a terminal or a container, so the old version has to come back at once.
            if (!await program.ReturnAsync(exception.Message).ConfigureAwait(false))
            {
                throw;
            }

            await output.WriteLineAsync($"The new version does not work here, so the old one is back. {exception.Message}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return Restart.ExitCode;
        }
    }

    /// <summary>Runs the node until it is told to stop or another version is in place.</summary>
    /// <param name="mode">Who runs it.</param>
    /// <param name="program">The program folder.</param>
    /// <param name="output">Receives messages.</param>
    /// <param name="cancellationToken">Stops the node.</param>
    /// <returns>The exit code.</returns>
    private static async Task<int> RunAsync(string mode, ProgramFolder program, TextWriter output, CancellationToken cancellationToken)
    {
        var setup = UpdateSetup.Create(program, IsServiced(mode), static () => true);
        await using var host = await StartAsync(IsManaged(mode), setup, cancellationToken).ConfigureAwait(false);
        if (host is null)
        {
            await output.WriteLineAsync("The node is already running.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return cancellationToken.IsCancellationRequested ? 0 : 1;
        }

        if (mode != Away)
        {
            // Nobody sees a window while the user is not signed in.
            host.CallUser = () => AppCaller.Call(program);
        }

        if (program.IsReplaced)
        {
            // Another version was installed while this one waited for its turn.
            return Restart.ExitCode;
        }

        if (!host.IsAtChosenAddress)
        {
            await output.WriteLineAsync("This computer does not have the chosen address now, so only its own programs reach the node.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }

        await output.WriteLineAsync($"The node is listening on port {host.Endpoint.Port}. Press Ctrl+C to stop.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        var work = mode == Away && OperatingSystem.IsWindows() ? RunUntilSignInAsync(host, cancellationToken) : host.RunUntilAsync(cancellationToken);
        await WatchAsync(program, work).ConfigureAwait(false);
        return host.Replaced.IsCompleted ? Restart.ExitCode : 0;
    }

    /// <summary>Starts the node.</summary>
    /// <param name="canWait">Whether to wait until another program that runs the node has ended.</param>
    /// <param name="setup">How the program can be updated, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The node, or <see langword="null"/> when another program runs it.</returns>
    private static async Task<NodeHost?> StartAsync(bool canWait, UpdateSetup? setup, CancellationToken cancellationToken)
    {
        var host = NodeHost.TryStart(AgentGridPaths.Node, setup: setup);
        while (host is null && canWait && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            host = NodeHost.TryStart(AgentGridPaths.Node, setup: setup);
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
        while (!cancellationToken.IsCancellationRequested && !host.Replaced.IsCompleted && !(host.IsIdle && SignInSignal.IsSet()))
        {
            using var look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            look.CancelAfter(Interval);
            await host.RunUntilAsync(look.Token).ConfigureAwait(false);
        }
    }
}
