// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Updates;

namespace AgentGrid.Core.Client;

/// <summary>Brings a new version to a host. The host decides alone whether and when it installs it.</summary>
internal static class UpdateSender
{
    /// <summary>How long a host may take to answer.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(2);

    /// <summary>How long a file may take, even over a slow line.</summary>
    private static readonly TimeSpan _filePatience = TimeSpan.FromMinutes(30);

    /// <summary>Offers a version and sends the files the host does not have.</summary>
    /// <param name="link">The host.</param>
    /// <param name="offer">The offer.</param>
    /// <param name="package">The version.</param>
    /// <param name="open">Opens a file of the version.</param>
    /// <param name="progress">Receives how many bytes are sent, and how many there are.</param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <returns>What the host does with the version.</returns>
    /// <exception cref="IOException">The files do not arrive.</exception>
    internal static async Task<UpdateStatus> SendAsync(
        NodeLink link,
        UpdateOffer offer,
        UpdatePackage package,
        Func<UpdateFile, CancellationToken, Task<Stream>> open,
        Action<long, long> progress,
        CancellationToken cancellationToken)
    {
        var status = await OfferAsync(link, offer, cancellationToken).ConfigureAwait(false);
        if (status.State != UpdateState.Receiving)
        {
            return status;
        }

        // Only files of the signed list are sent, whatever a host asks for.
        var platform = link.Platform;
        var files = Array.FindAll(package.List.Files, file => file.Platform == platform && Array.IndexOf(status.Missing, file.Hash) >= 0);
        var (sent, total) = (0L, 0L);
        foreach (var file in files)
        {
            total += file.Size;
        }

        foreach (var file in files)
        {
            var before = sent;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_filePatience);
            await using var content = await open(file, limit.Token).ConfigureAwait(false);
            await HostCalls.UploadAsync(link, file.Hash, content, limit.Token, position => progress(before + position, total)).ConfigureAwait(false);
            sent += file.Size;
        }

        // One round is enough for an honest host. The others wait for their turn.
        status = await OfferAsync(link, offer, cancellationToken).ConfigureAwait(false);
        return status.State != UpdateState.Receiving ? status : throw new IOException("The host did not keep the files of the new version.");
    }

    /// <summary>Offers a version.</summary>
    /// <param name="link">The host.</param>
    /// <param name="offer">The offer.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What the host needs or does.</returns>
    /// <exception cref="IOException">The host does not answer.</exception>
    internal static async Task<UpdateStatus> OfferAsync(NodeLink link, UpdateOffer offer, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_patience);
        try
        {
            return await HostCalls.OfferUpdateAsync(link, offer, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The host does not answer.");
        }
    }
}
