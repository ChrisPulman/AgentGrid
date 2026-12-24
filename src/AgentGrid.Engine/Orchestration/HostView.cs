// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is the last known state of a host.</summary>
/// <param name="Link">The state of the link.</param>
/// <param name="Agents">The host's agents.</param>
/// <param name="Status">The host's load.</param>
internal sealed record HostView(LinkStatus Link, AgentInstallation[] Agents, NodeStatus Status);
