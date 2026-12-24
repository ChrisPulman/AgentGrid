// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Pairs a link's state with the reason for it.</summary>
/// <param name="State">The state.</param>
/// <param name="Reason">What went wrong, or an empty string.</param>
internal readonly record struct LinkStatus(LinkState State, string Reason);
