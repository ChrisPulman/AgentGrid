// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Hosting;

/// <summary>A call and who waits for it.</summary>
internal sealed class OpenCall
{
    /// <summary>Gets or sets the newest connection of the caller.</summary>
    public required FrameSender Sender { get; set; }

    /// <summary>Gets a value indicating whether the call does work that must not be cut off.</summary>
    public required bool IsWork { get; init; }

    /// <summary>Gets or sets the reply once it is known.</summary>
    public CallReply? Reply { get; set; }
}
