// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>The task and actual worker whose returned project is being merged.</summary>
/// <param name="TaskId">The parent task.</param>
/// <param name="RunId">The returned worker run.</param>
/// <param name="Worker">The node, provider and sub-task evidence.</param>
internal sealed record OriginActor(Guid TaskId, Guid RunId, string Worker);
