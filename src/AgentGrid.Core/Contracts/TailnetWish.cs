// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Names what a master wants from the private network of a host.</summary>
internal enum TailnetWish
{
    /// <summary>Only its state.</summary>
    Read = 0,

    /// <summary>The program of the network.</summary>
    Install = 1,

    /// <summary>A connection. The user signs in on a web page.</summary>
    Connect = 2,
}
