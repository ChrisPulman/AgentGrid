// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Says what the sender of an update wants. The numbers cross the link and never change.</summary>
[Flags]
internal enum UpdateWish
{
    /// <summary>The host decides everything.</summary>
    None = 0,

    /// <summary>The host does not wait for its agents.</summary>
    Now = 1 << 0,

    /// <summary>The host tries a version again that did not work before.</summary>
    Retry = 1 << 1,

    /// <summary>The owner of the host agrees. Only a program of that owner can say so.</summary>
    Approve = 1 << 2,
}
