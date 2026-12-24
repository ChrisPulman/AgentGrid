// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Says what a host must not do now.</summary>
[Flags]
internal enum HostNeeds
{
    /// <summary>Everything is allowed.</summary>
    None = 0,

    /// <summary>The host must not go to sleep.</summary>
    Awake = 1 << 0,

    /// <summary>The host must not be turned off.</summary>
    Running = 1 << 1,
}
