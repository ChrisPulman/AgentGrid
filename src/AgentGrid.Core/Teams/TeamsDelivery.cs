// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Teams;

/// <summary>A short-lived routing handle for verified inbound activity.</summary>
/// <param name="Route">Opaque relay identifier.</param>
/// <param name="Message">Command for the Master.</param>
internal sealed record TeamsDelivery(Guid Route, TeamsInbound Message);
