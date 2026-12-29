// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentGrid.Node.Service;

/// <summary>Keeps the node running inside one user's Windows session.</summary>
/// <param name="userSid">The user.</param>
/// <param name="isAdministrator">Whether the node gets the administrator rights of its owner.</param>
/// <param name="isHeadless">Whether the node stays outside interactive sessions.</param>
[SupportedOSPlatform("windows")]
internal sealed class UserSessionSupervisor(string userSid, bool isAdministrator, bool isHeadless = false)
{
    /// <summary>How many looks to skip after Windows refused to act for a user who is not signed in.</summary>
    private const int Patience = 12;

    /// <summary>How often to look for the user's session or a stopped node.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>Installs new versions.</summary>
    private readonly ServiceUpdate _update = new(userSid);

    /// <summary>The owner and independent launch options.</summary>
    private readonly ServiceConfiguration _configuration = new(userSid, isAdministrator, isHeadless);

    /// <summary>When the node was started, as a timestamp.</summary>
    private long _startedAt;

    /// <summary>The looks that are left to skip.</summary>
    private int _pause;

    /// <summary>Starts the node whenever it is not running, in the user's session or, before the user signs in, without one.</summary>
    /// <param name="cancellationToken">Stops the node and the supervisor.</param>
    /// <returns>A task that ends with the supervisor, or when another version is in place.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        if (await _update.BeginAsync().ConfigureAwait(false))
        {
            return;
        }

        UserProcess? node = null;
        using var signal = SignInSignal.Create(userSid);
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                if (node is { HasExited: false })
                {
                    if (_configuration.ShouldSwitch(node.IsAway, !isHeadless && node.IsAway && UserProcess.IsSignedIn(userSid)))
                    {
                        // Some sign-ins of agents and Git only work in the user's session, so the node moves there when it is idle.
                        _ = signal.Set();
                    }

                    await _update.ConfirmAsync(TimeProvider.System.GetElapsedTime(_startedAt)).ConfigureAwait(false);
                    continue;
                }

                if (await HandleEndAsync(node, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                node?.Dispose();
                _ = signal.Reset();
                node = Start();
                _startedAt = TimeProvider.System.GetTimestamp();
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The service is stopping. Disposing the node's job below ends the node and its agents.
            await _update.ForgiveAsync().ConfigureAwait(false);
        }
        finally
        {
            node?.Dispose();
        }
    }

    /// <summary>Handles the end of the node.</summary>
    /// <param name="node">The node, or <see langword="null"/> when none was running.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Whether another version is in place, so that the service has to start again.</returns>
    private async Task<bool> HandleEndAsync(UserProcess? node, CancellationToken cancellationToken)
    {
        if (node is null)
        {
            return false;
        }

        if (node.ExitCode is not (0 or Restart.ExitCode))
        {
            ServiceLog.Warn($"The node ended with 0x{node.ExitCode:X8}. It is started again.");
        }

        return await _update.HandleEndAsync(node, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the node.</summary>
    /// <returns>The node, or <see langword="null"/> when it has to wait for the user.</returns>
    private UserProcess? Start()
    {
        var command = $"\"{Environment.ProcessPath}\" run ";
        try
        {
            if (_configuration.UseInteractiveSession && UserProcess.TryStart(userSid, command + NodeRunner.Wait, isAdministrator) is { } node)
            {
                return node;
            }

            if (_pause == 0)
            {
                return UserProcess.StartAway(userSid, command + NodeRunner.Away, isAdministrator);
            }

            _pause--;
        }
        catch (Exception exception) when (exception is Win32Exception or IdentityNotMappedException)
        {
            ServiceLog.Warn($"The node could not start: {exception.Message}");
            _pause = Patience;
        }

        return null;
    }
}
