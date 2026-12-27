// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Carries one event of a host to the user interface.</summary>
/// <param name="HostId">The host.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Lane">The part of the task.</param>
/// <param name="Number">The number of a question.</param>
/// <param name="Text">The text that arrived since the last update.</param>
/// <param name="Value">The content of any other event.</param>
internal readonly record struct FeedEvent(
    Guid HostId,
    FeedKind Kind,
    LaneKey Lane,
    int Number,
    StringBuilder? Text,
    object? Value)
{
    /// <summary>Gets the last host event represented by this update.</summary>
    public uint Sequence { get; init; }
}
