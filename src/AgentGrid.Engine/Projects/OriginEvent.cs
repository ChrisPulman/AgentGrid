// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>One observed transition of a file in a local checkout.</summary>
/// <param name="Path">Repository relative path.</param>
/// <param name="Before">Previous blob, empty for a new file.</param>
/// <param name="After">Result blob, empty for deletion.</param>
/// <param name="Head">Checkout revision at the time of the change.</param>
/// <param name="TaskId">Parent task or empty for an editor save.</param>
/// <param name="RunId">Delegated run or empty for an editor save.</param>
/// <param name="Worker">Worker identity for delegated changes.</param>
/// <param name="Conflict">Whether the result is ambiguous.</param>
/// <param name="When">Time of the observation.</param>
internal sealed record OriginEvent(string Path, string Before, string After, string Head, Guid TaskId, Guid RunId, string Worker, bool Conflict, DateTimeOffset When);
