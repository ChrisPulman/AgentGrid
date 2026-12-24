// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;

namespace AgentGrid.Node.Service;

/// <summary>Keeps the node running inside one user's Windows session.</summary>
/// <param name="userSid">The user.</param>
[SupportedOSPlatform("windows")]
internal sealed class UserSessionSupervisor(string userSid)
{
    /// <summary>How often to look for the user's session or a stopped node.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>Starts the node whenever the user is signed in and it is not running.</summary>
    /// <param name="cancellationToken">Stops the node and the supervisor.</param>
    /// <returns>A task that ends with the supervisor.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        UserProcess? node = null;
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                if (node is { HasExited: false })
                {
                    continue;
                }

                node?.Dispose();
                node = UserProcess.TryStart(userSid, $"\"{Environment.ProcessPath}\" run");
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
}
