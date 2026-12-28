// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services;

/// <summary>Retains the stable identity and lifecycle of one locally managed checkout.</summary>
/// <param name="Id">The stable registry identity.</param>
/// <param name="Root">The source project root.</param>
/// <param name="Target">The independent checkout path.</param>
/// <param name="Branch">The checkout branch.</param>
/// <param name="Options">The settings reviewed when the checkout was created.</param>
/// <param name="Archived">Whether the checkout is archived.</param>
/// <param name="Removed">Whether the checkout was removed while retaining its registry history.</param>
internal sealed record WorktreeEntry(Guid Id, string Root, string Target, string Branch, WorktreeOptions Options, bool Archived, bool Removed)
{
    /// <summary>Gets the branch label and its retained lifecycle status.</summary>
    [JsonIgnore]
    public string Label => (Removed, Archived) switch
    {
        (true, _) => $"{Branch} (removed)",
        (_, true) => $"{Branch} (archived)",
        _ => $"{Branch} (active)",
    };
}
