// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A point-in-time inspection of one change.</summary>
/// <param name="Change">The inspected change.</param>
/// <param name="Base">Reviewed destination commit.</param>
/// <param name="Gate">Reason merging is unavailable, or empty.</param>
/// <param name="Signals">Checks and discussions.</param>
internal sealed record ForgeReview(ForgeChange Change, string Base, string Gate, ForgeSignal[] Signals);
