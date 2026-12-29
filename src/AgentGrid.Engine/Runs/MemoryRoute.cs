// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Runs;

/// <summary>Describes one provider selected for a task.</summary>
/// <param name="Host">Executing node.</param>
/// <param name="Installation">Provider identifier.</param>
/// <param name="Kind">Agent product.</param>
/// <param name="Hosted">Whether execution is in the cloud.</param>
/// <param name="Native">Negotiated ACP native access, if known.</param>
/// <param name="HostName">Display name of the executing node when selected.</param>
internal sealed record MemoryRoute(Guid Host, string Installation, AgentKind Kind, bool Hosted, bool? Native, string? HostName);
