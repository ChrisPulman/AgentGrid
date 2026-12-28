// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>An authenticated bot action.</summary>
/// <param name="Action">Requested operation.</param>
/// <param name="Id">Selected bot.</param>
internal sealed record BotCommand(BotAction Action, Guid Id)
{
    /// <summary>Gets settings for a newly approved identity.</summary>
    public BotDefinition? Definition { get; init; }
}
