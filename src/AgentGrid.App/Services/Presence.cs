// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services;

/// <summary>Knows whether somebody uses the window. The node asks from another thread.</summary>
/// <param name="timeProvider">The clock.</param>
internal sealed class Presence(TimeProvider timeProvider)
{
    /// <summary>How long nobody may have touched the window before it counts as unused.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(5);

    /// <summary>When the window was used last, as a timestamp.</summary>
    private long _usedAt = timeProvider.GetTimestamp();

    /// <summary>Gets or sets what says whether the user has begun something that is not sent yet.</summary>
    public Func<bool> HasDraft { get; set; } = static () => false;

    /// <summary>Gets a value indicating whether nobody uses the window.</summary>
    public bool IsAway => timeProvider.GetElapsedTime(Volatile.Read(ref _usedAt)) > _patience && !HasDraft();

    /// <summary>Notes that somebody uses the window.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Touch() => Volatile.Write(ref _usedAt, timeProvider.GetTimestamp());
}
