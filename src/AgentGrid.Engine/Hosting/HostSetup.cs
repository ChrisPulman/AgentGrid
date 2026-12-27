// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Network;

namespace AgentGrid.Engine.Hosting;

/// <summary>Holds what a master can install and set up on this host.</summary>
/// <param name="Updater">Updates installed agents and installs missing ones.</param>
/// <param name="Tailnet">Sets up the private network.</param>
internal sealed record HostSetup(AgentUpdater Updater, TailnetService Tailnet);
