// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>Evidence for one observed or unexplained transition in the current diff.</summary>
/// <param name="Path">Changed file.</param>
/// <param name="Kind">Filterable origin.</param>
/// <param name="Actor">Worker or local action.</param>
/// <param name="Task">Parent task identity.</param>
/// <param name="Evidence">Basis and limitations of the label.</param>
internal sealed record OriginRow(string Path, string Kind, string Actor, string Task, string Evidence);
