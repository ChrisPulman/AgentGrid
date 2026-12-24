// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Holds the fixed numbers both ends of a link agree on.</summary>
internal static class ProtocolLimits
{
    /// <summary>The protocol version.</summary>
    public const int Version = 3;

    /// <summary>The port a node listens on unless told otherwise.</summary>
    public const int DefaultPort = 47_821;

    /// <summary>The bytes before each payload: a four-byte length and a one-byte kind.</summary>
    public const int HeaderSize = 5;

    /// <summary>The largest payload accepted from an authenticated peer.</summary>
    public const int MaxPayload = 4 * 1024 * 1024;

    /// <summary>The largest payload accepted before a peer has authenticated.</summary>
    public const int MaxGreeting = 4 * 1024;

    /// <summary>The most unsent bytes kept for a slow peer before the link is dropped.</summary>
    public const int MaxBacklog = 32 * 1024 * 1024;

    /// <summary>How often each side sends something, even when there is nothing to say.</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(5);

    /// <summary>How long a silent peer is trusted before the link is given up.</summary>
    public static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(20);
}
