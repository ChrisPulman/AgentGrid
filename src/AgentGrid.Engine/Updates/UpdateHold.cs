// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Asks a host to stop for its update.</summary>
/// <param name="IsNow">Whether somebody has decided not to wait for the agents.</param>
/// <param name="HasOtherProtocol">Whether the host cannot talk to the other hosts any more until they are updated as well.</param>
/// <param name="Waited">How long the update has been waiting.</param>
internal readonly record struct UpdateHold(bool IsNow, bool HasOtherProtocol, TimeSpan Waited);
