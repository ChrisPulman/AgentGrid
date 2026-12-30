// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is what an agent wants from the user: the permission to do something, or answers.</summary>
/// <param name="Activity">What the agent wants to do.</param>
/// <param name="Questions">What it wants to know. The list is empty when it only needs a permission.</param>
internal sealed record RunQuestion(RunActivity Activity, AgentQuestion[] Questions)
{
    /// <summary>Gets a value indicating whether a provider explicitly requested ordinary task information.</summary>
    public bool IsClarification { get; init; }

    /// <summary>Gets the private memory operation, never recorded as an approval.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string MemoryOperation { get; init; } = string.Empty;

    /// <summary>Gets the private memory input, retained only in transit.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string MemoryText { get; init; } = string.Empty;

    /// <inheritdoc/>
    public override string ToString() => nameof(RunQuestion);
}
