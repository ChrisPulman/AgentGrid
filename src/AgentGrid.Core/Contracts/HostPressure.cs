// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes how strained a node's host is.</summary>
internal enum HostPressure
{
    /// <summary>The host has room for more agents.</summary>
    Calm = 0,

    /// <summary>The processor limits how many agents may run.</summary>
    ProcessorBound = 1,

    /// <summary>Free memory limits how many agents may run.</summary>
    MemoryBound = 2,

    /// <summary>The host is short of resources and starts nothing new.</summary>
    Critical = 3,
}
