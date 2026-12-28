// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Contracts;

/// <summary>One provider-owned child update, carried by its parent lane without creating a grid run.</summary>
/// <param name="Id">A process-scoped child identifier.</param>
/// <param name="State">A new state, or empty to keep the previous state.</param>
internal sealed record NativeChildEvent(string Id, string State)
{
    /// <summary>Gets the provider's label.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the native parent, or empty for the grid lane.</summary>
    public string ParentId { get; init; } = string.Empty;

    /// <summary>Gets a public answer fragment.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets a tool description.</summary>
    public string Tool { get; init; } = string.Empty;

    /// <summary>Gets cumulative child input for display only.</summary>
    public long? InputTokens { get; init; }

    /// <summary>Gets cumulative child output for display only.</summary>
    public long? OutputTokens { get; init; }

    /// <summary>Gets the owning node for a live control.</summary>
    public Guid HostId { get; init; }

    /// <summary>Gets the physical attempt that owns the live child.</summary>
    public Guid RunId { get; init; }

    /// <summary>Gets a short-lived routing identifier specific to one child turn.</summary>
    public Guid ControlId { get; init; }

    /// <summary>Gets whether the active provider accepts targeted input.</summary>
    public bool CanMessage { get; init; }

    /// <summary>Projects this update into a backwards-compatible activity.</summary>
    /// <returns>The parent lane activity.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal RunActivity ToActivity() => new("Native child", State) { Child = this };
}
