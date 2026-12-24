// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Keeps a host from sleeping, and from being turned off where the operating system allows that.</summary>
internal interface IHostGuard : IDisposable
{
    /// <summary>Gets a value indicating whether the operating system accepted the last wish.</summary>
    bool IsHeld { get; }

    /// <summary>Says what the host needs now. Saying the same again costs nothing.</summary>
    /// <param name="needs">What the host needs.</param>
    void Hold(HostNeeds needs);
}
