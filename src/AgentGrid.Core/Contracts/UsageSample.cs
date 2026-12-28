// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>One cumulative physical attempt, independent of transcript copies and handovers.</summary>
/// <param name="RunId">Unique physical attempt.</param>
/// <param name="HostId">Executing machine.</param>
/// <param name="Host">Machine label when reported.</param>
/// <param name="InstallationId">Agent installation on this host.</param>
/// <param name="Agent">Configured agent label.</param>
/// <param name="Model">Requested model or empty for the provider default.</param>
/// <param name="ProjectId">Associated project, or empty for unscoped tasks.</param>
/// <param name="Project">Project name at execution.</param>
/// <param name="Started">Assignment timestamp.</param>
/// <param name="Reported">Last provider report or null.</param>
/// <param name="InputTokens">Total input including cache reads.</param>
/// <param name="OutputTokens">Generated output.</param>
/// <param name="CachedInputTokens">Known cache hits within input.</param>
/// <param name="Finished">Whether the attempt ended.</param>
internal sealed record UsageSample(
    Guid RunId,
    Guid HostId,
    string Host,
    string InstallationId,
    string Agent,
    string Model,
    Guid ProjectId,
    string Project,
    DateTimeOffset Started,
    DateTimeOffset? Reported,
    long? InputTokens,
    long? OutputTokens,
    long? CachedInputTokens,
    bool Finished);
