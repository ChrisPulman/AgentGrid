// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A bounded local bridge response.</summary>
/// <param name="TaskId">The accepted task or an empty identifier.</param>
/// <param name="Problem">The failure, if any.</param>
internal sealed record EditorReply(Guid TaskId, string Problem);
