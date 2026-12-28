// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Identifies a configured project server and one reviewed invocation.</summary>
/// <param name="Project">Saved project identity.</param>
/// <param name="Folder">Selected checkout.</param>
/// <param name="Server">Configured registration name.</param>
/// <param name="Request">Bounded JSON-RPC tools/call request.</param>
internal sealed record ReplyToolRequest(Guid Project, string Folder, string Server, string Request);
