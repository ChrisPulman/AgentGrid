// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads the pictures of a prompt for agents that take them as part of it.</summary>
internal static class PromptImages
{
    /// <summary>The largest picture Claude accepts, and the others take at least as much. Larger ones are only mentioned with their path.</summary>
    private const int MaxImage = 3_500_000;

    /// <summary>Reads the pictures.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The pictures.</returns>
    internal static async Task<List<(string MediaType, byte[] Content)>> ReadAsync(RunRequest request, CancellationToken cancellationToken)
    {
        var images = new List<(string MediaType, byte[] Content)>();
        for (var index = 0; index < request.Files.Length; index++)
        {
            var attachment = request.Attachments[index];
            if (attachment.IsImage && attachment.Size <= MaxImage)
            {
                images.Add((attachment.MediaType, await File.ReadAllBytesAsync(request.Files[index], cancellationToken).ConfigureAwait(false)));
            }
        }

        return images;
    }
}
