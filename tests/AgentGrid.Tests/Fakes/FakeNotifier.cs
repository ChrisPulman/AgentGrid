// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.Tests.Fakes;

/// <summary>Remembers what the user would see and hear.</summary>
internal sealed class FakeNotifier : INotifier
{
    /// <inheritdoc/>
    public bool IsWatched { get; set; }

    /// <summary>Gets the notices.</summary>
    public List<Notice> Notices { get; } = [];

    /// <summary>Gets the volumes of the sounds.</summary>
    public List<int> Sounds { get; } = [];

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Show(Notice notice) => Notices.Add(notice);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Play(int volume) => Sounds.Add(volume);
}
