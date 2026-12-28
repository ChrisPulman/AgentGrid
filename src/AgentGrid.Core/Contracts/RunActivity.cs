// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes something an agent did or wants to do.</summary>
/// <param name="Title">The tool or action.</param>
/// <param name="Detail">The command, file or query involved.</param>
internal readonly record struct RunActivity(string Title, string Detail)
{
    /// <summary>The title of a cumulative attributed task usage snapshot.</summary>
    internal const string TaskUsage = "Task usage";

    /// <summary>The title of something that the user has written while a task works.</summary>
    internal const string UserMessage = "Your message";

    /// <summary>Gets an optional provider-native event, independent of the parent transcript.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeChildEvent? Child { get; init; }

    /// <summary>Gets the attributed cumulative reports behind a task usage summary.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public UsageSample[]? Samples { get; init; }

    /// <summary>Gets an optional interactive tool reply.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RunReply? Reply { get; init; }
}
