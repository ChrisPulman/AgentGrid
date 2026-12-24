// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Updates;

/// <summary>Finds out whether a version that has just been installed works.</summary>
internal static class Trial
{
    /// <summary>How long a new version has to work before the old one is given up.</summary>
    private static readonly TimeSpan _time = TimeSpan.FromSeconds(60);

    /// <summary>When a new version has to answer on its port.</summary>
    private static readonly TimeSpan _checkTime = TimeSpan.FromSeconds(20);

    /// <summary>Checks that the new version works, and keeps it then. Only the program that runs the node calls this.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="home">The node's folder.</param>
    /// <param name="cancellationToken">Ends with the node.</param>
    /// <returns>A task that ends when the new version is kept, or has to stop before that. It fails when the node does not answer.</returns>
    /// <exception cref="InvalidOperationException">The node does not answer.</exception>
    internal static async Task RunAsync(ProgramFolder program, string home, CancellationToken cancellationToken)
    {
        if (!program.IsOnTrial)
        {
            return;
        }

        try
        {
            // The owner may have chosen an address that this computer does not always have. No version could answer there without it.
            do
            {
                await Task.Delay(_checkTime, cancellationToken).ConfigureAwait(false);
            }
            while (!HostAddresses.IsHere(new NodeStore(home).LoadSettings().Address));

            if ((await NodeHost.CheckAsync(home).ConfigureAwait(false)).Length > 0)
            {
                throw new InvalidOperationException("The node of the new version does not answer.");
            }

            await Task.Delay(_time - _checkTime, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await program.ForgiveAsync().ConfigureAwait(false);
            return;
        }

        if (program.CanChange())
        {
            await program.ConfirmAsync().ConfigureAwait(false);
        }
    }
}
