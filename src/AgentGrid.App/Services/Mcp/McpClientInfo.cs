// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Mcp;

/// <summary>Public view of a grant, without the capability.</summary>
/// <param name="Id">Revocation identifier.</param>
/// <param name="Name">Client label.</param>
/// <param name="Scope">Pinned target.</param>
/// <param name="Permissions">Approved actions.</param>
internal sealed record McpClientInfo(Guid Id, string Name, string Scope, string Permissions);
