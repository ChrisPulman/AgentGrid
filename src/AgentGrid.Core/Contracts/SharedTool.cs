// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A reviewed host-local project tool or skill.</summary>
/// <param name="Name">Unique capability name.</param>
/// <param name="Version">Owner-selected version.</param>
/// <param name="Url">Stateless MCP endpoint, empty for skills.</param>
/// <param name="Credential">Node environment variable name only.</param>
/// <param name="Skill">Reviewed skill instructions.</param>
/// <param name="Tools">Discovered tool names.</param>
/// <param name="Revision">Node-assigned immutable version identifier.</param>
internal sealed record SharedTool(string Name, string Version, string Url, string Credential, string Skill, string[] Tools, Guid Revision);
