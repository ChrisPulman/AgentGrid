// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests.Fakes;

/// <summary>Stands in for the program where a test needs no queue.</summary>
internal sealed class NoQueues : IQueueOwner
{
    /// <inheritdoc/>
    public void SaveQueues()
    {
    }

    /// <inheritdoc/>
    public void Advance(ThreadViewModel thread)
    {
    }

    /// <inheritdoc/>
    public void Steer(ThreadViewModel thread, QueuedTaskViewModel item)
    {
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryEdit(QueuedTaskViewModel item) => false;
}
