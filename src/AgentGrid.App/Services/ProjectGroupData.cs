// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services;

/// <summary>The versioned private project group registry.</summary>
internal sealed record ProjectGroupData
{
    /// <summary>Gets the registry format version.</summary>
    [JsonRequired]
    public int Version { get; init; } = 1;

    /// <summary>Gets the saved groups.</summary>
    [JsonRequired]
    public ProjectGroup[] Groups { get; init; } = [];
}
