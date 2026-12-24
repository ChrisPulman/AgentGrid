// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Identifies one stream of events. Lane zero belongs to the run itself, and each sub-task of an orchestrator has its own lane.</summary>
/// <param name="RunId">The run or task.</param>
/// <param name="Lane">The lane.</param>
internal readonly record struct LaneKey(Guid RunId, int Lane);
