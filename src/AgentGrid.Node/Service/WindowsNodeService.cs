// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security.Principal;
using System.ServiceProcess;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.Node.Service;

/// <summary>
/// Connects the node to the Windows service manager. Agents need their user's accounts, so the system service starts the
/// node inside that user's session. A service set to log on as the user runs the node itself.
/// </summary>
/// <param name="userSid">The user whose agents the service runs.</param>
[SupportedOSPlatform("windows")]
internal sealed class WindowsNodeService(string userSid) : ServiceBase
{
    /// <summary>How long the service may take to stop.</summary>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Stops the service.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The service's work.</summary>
    private Task _work = Task.CompletedTask;

    /// <inheritdoc/>
    protected override void OnStart(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        _work = identity.IsSystem
            ? Task.Run(() => new UserSessionSupervisor(userSid).RunAsync(_stop.Token))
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
    /// <returns>A task that ends with the node.</returns>
    /// <exception cref="InvalidOperationException">Another process already runs the node.</exception>
    private async Task RunNodeAsync()
    {
        await using var host = NodeHost.TryStart(AgentGridPaths.Node) ?? throw new InvalidOperationException("The node is already running.");
        await host.RunUntilAsync(_stop.Token).ConfigureAwait(false);
    }

    /// <summary>Stops the service when its work fails, so that Windows starts it again.</summary>
    /// <returns>A task that ends with the work.</returns>
    private async Task ReportFailureAsync()
    {
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        ExitCode = 1;
        Stop();
    }
}
