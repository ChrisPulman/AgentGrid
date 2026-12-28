// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Tests.Fakes;

/// <summary>Builds clients for in-process service fixtures.</summary>
internal static class ChannelClientExtensions
{
    /// <summary>Creates clients for the test transport.</summary>
    /// <param name="handler">Fixture handler.</param>
    extension(HttpMessageHandler handler)
    {
        /// <summary>Creates a client isolated to this fixture.</summary>
        /// <returns>A client without network access.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal HttpClient CreateClient() => new(handler, disposeHandler: false);
    }
}
