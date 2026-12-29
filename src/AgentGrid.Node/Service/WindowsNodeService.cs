// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security.Principal;
using System.ServiceProcess;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Node.Service;

/// <summary>
/// Connects the node to the Windows service manager. Agents need their user's accounts, so the system service starts the
/// node inside that user's session. A service set to log on as the user runs the node itself.
/// </summary>
/// <param name="userSid">The user whose agents the service runs.</param>
/// <param name="isAdministrator">Whether they get all rights of that user.</param>
/// <param name="isHeadless">Whether the node stays outside interactive sessions.</param>
[SupportedOSPlatform("windows")]
internal sealed class WindowsNodeService(string userSid, bool isAdministrator, bool isHeadless = false) : ServiceBase
{
    /// <summary>How long the service may take to stop.</summary>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(20);

    /// <summary>How long Windows may take to notice that the service runs. It does not start one again that ends before that.</summary>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Stops the service.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The service's work.</summary>
    private Task _work = Task.CompletedTask;

    /// <inheritdoc/>
    protected override void OnStart(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (isHeadless && !identity.IsSystem)
        {
            throw new InvalidOperationException("Headless mode requires the service supervisor to launch the configured owner.");
        }

        _work = identity.IsSystem
            ? Task.Run(() => new UserSessionSupervisor(userSid, isAdministrator, isHeadless).RunAsync(_stop.Token))
            : Task.Run(RunNodeAsync);
        _ = ReportFailureAsync();
    }

    /// <inheritdoc/>
    protected override void OnStop()
    {
        _stop.Cancel();
        _ = Task.WaitAny([_work], StopTimeout);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Runs the node in this process.</summary>
    /// <returns>A task that ends with the node, or when another version is in place.</returns>
    /// <exception cref="InvalidOperationException">Another process already runs the node.</exception>
    private async Task RunNodeAsync()
    {
        var program = new ProgramFolder(Restart.Location, TimeProvider.System);
        if (!NodeHost.IsRunning(AgentGridPaths.Node) && await program.BeginAsync().ConfigureAwait(false) == ProgramStart.Restart)
        {
            return;
        }

        var setup = UpdateSetup.Create(program, isService: false, static () => true);
        await using var host = NodeHost.TryStart(AgentGridPaths.Node, setup: setup) ?? throw new InvalidOperationException("The node is already running.");
        await NodeRunner.WatchAsync(program, host.RunUntilAsync(_stop.Token)).ConfigureAwait(false);
    }

    /// <summary>Ends the program when its work ends by itself, after a failure or an update. Windows starts a service again that did not say goodbye.</summary>
    /// <returns>A task that ends with the work.</returns>
    private async Task ReportFailureAsync()
    {
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        if (_work.Exception is { } problem)
        {
            ServiceLog.Warn($"The service starts again: {problem.InnerException?.Message}");
        }

        await Task.Delay(StartTimeout).ConfigureAwait(false);
        Environment.Exit(Restart.ExitCode);
    }
}
