// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Checks out only reviewed non-fork source branches without overwriting a local branch.</summary>
internal static partial class ForgeBranches
{
    /// <summary>Fetches an exact reviewed source and switches a clean checkout.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="target">The origin destination.</param>
    /// <param name="change">The reviewed change.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The checkout operation.</returns>
    /// <exception cref="InvalidOperationException">The remote or local branch changed.</exception>
    internal static async Task CheckoutAsync(string root, ForgeTarget target, ForgeChange change, CancellationToken token)
    {
        await RequireDestinationAsync(root, target, token).ConfigureAwait(false);
        await RequireCleanAsync(root, token).ConfigureAwait(false);
        await RequireBranchAsync(root, change.Branch, token).ConfigureAwait(false);
        if (change.Fork || await RemoteAsync(root, target, change.Branch, token).ConfigureAwait(false) != change.Head)
        {
            throw new InvalidOperationException("The source is a fork or changed since review. Refresh its details.");
        }

        var temporary = $"refs/agentgrid-forge/{Guid.NewGuid():N}";
        try
        {
            _ = await ReadAsync(root, ["fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--", target.Url, $"{Heads}{change.Branch}:{temporary}"], token).ConfigureAwait(false);
            var fetched = await ReadAsync(root, [Revision, "--verify", $"{temporary}^{{commit}}"], token).ConfigureAwait(false);
            if (fetched != change.Head)
            {
                throw new InvalidOperationException("The remote branch moved while fetching. Refresh its details.");
            }

            await SwitchAsync(root, change, token).ConfigureAwait(false);
        }
        finally
        {
            _ = await Git.RunAsync(root, ["update-ref", "-d", temporary], CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Preserves an existing local branch unless it already names the reviewed commit.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="change">The reviewed source.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The switch.</returns>
    /// <exception cref="InvalidOperationException">A different local branch would be overwritten.</exception>
    private static async Task SwitchAsync(string root, ForgeChange change, CancellationToken token)
    {
        var local = await Git.RunAsync(root, [Revision, "--verify", "--quiet", $"{Heads}{change.Branch}^{{commit}}"], token).ConfigureAwait(false);
        if (local.IsSuccess && local.Output.TrimEnd('\r', '\n') != change.Head)
        {
            throw new InvalidOperationException("The local branch has a different commit. Review it before checking out this change.");
        }

        await RequireCleanAsync(root, token).ConfigureAwait(false);
        string[] arguments = local.IsSuccess
            ? ["switch", "--no-guess", "--no-overwrite-ignore", "--", change.Branch]
            : ["switch", "--no-guess", "--no-overwrite-ignore", "-c", change.Branch, change.Head];
        _ = await ReadAsync(root, arguments, token).ConfigureAwait(false);
    }
}
