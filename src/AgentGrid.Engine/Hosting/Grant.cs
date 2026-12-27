// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Hosting;

/// <summary>Is what a master gets when it is paired.</summary>
/// <param name="Token">Its secret from now on.</param>
/// <param name="Proof">What proves to a master with a short code that this node knows the code, or an empty string.</param>
internal readonly record struct Grant(string Token, string Proof)
{
    /// <summary>Gets nothing, which is what every other caller gets.</summary>
    public static Grant None { get; } = new(string.Empty, string.Empty);
}
