// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads one approved source and returns reviewed replies.</summary>
internal interface IServiceChannel
{
    /// <summary>Reads messages from the approved principal and location.</summary>
    /// <param name="source">Connected account.</param>
    /// <param name="token">Stops retrieval.</param>
    /// <returns>Matching posts.</returns>
    Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token);

    /// <summary>Posts a reviewed reply to the original destination.</summary>
    /// <param name="source">Connected account.</param>
    /// <param name="post">Original message.</param>
    /// <param name="text">Reviewed content.</param>
    /// <param name="token">Stops transmission.</param>
    /// <returns>The send operation.</returns>
    Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token);
}
