// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentGrid.Node.Service;

/// <summary>Keeps the node running inside one user's Windows session.</summary>
/// <param name="userSid">The user.</param>
[SupportedOSPlatform("windows")]
internal sealed class UserSessionSupervisor(string userSid)
{
    /// <summary>How many looks to skip after Windows refused to act for a user who is not signed in.</summary>
    private const int Patience = 12;

    /// <summary>How often to look for the user's session or a stopped node.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>The looks that are left to skip.</summary>
    private int _pause;

    /// <summary>Starts the node whenever it is not running, in the user's session or, before the user signs in, without one.</summary>
    /// <param name="cancellationToken">Stops the node and the supervisor.</param>
    /// <returns>A task that ends with the supervisor.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        UserProcess? node = null;
        using var signal = SignInSignal.Create(userSid);
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                if (node is { HasExited: false })
                {
                    if (node.IsAway && UserProcess.IsSignedIn(userSid))
                    {
                        // Some sign-ins of agents and Git only work in the user's session, so the node moves there when it is idle.
                        _ = signal.Set();
                    }

                    continue;
                }

                if (node is { ExitCode: not 0 })
                {
                    ServiceLog.Warn($"The node ended with 0x{node.ExitCode:X8}. It is started again.");
                }

                node?.Dispose();
                _ = signal.Reset();
                node = Start();
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The service is stopping. Disposing the node's job below ends the node and its agents.
            System.Diagnostics.Debug.WriteLine("Stopping.");
        }
        finally
        {
            node?.Dispose();
        }
    }

    /// <summary>Starts the node.</summary>
    /// <returns>The node, or <see langword="null"/> when it has to wait for the user.</returns>
    private UserProcess? Start()
    {
        var command = $"\"{Environment.ProcessPath}\" run ";
        try
        {
            if (UserProcess.TryStart(userSid, command + NodeRunner.Wait) is { } node)
            {
                return node;
            }

            if (_pause == 0)
            {
                return UserProcess.StartAway(userSid, command + NodeRunner.Away);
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
