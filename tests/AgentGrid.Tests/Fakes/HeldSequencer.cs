// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs work like another sequencer, but can hold it back as a busy computer does.</summary>
/// <param name="inner">The other sequencer.</param>
internal sealed class HeldSequencer(ISequencer inner) : ISequencer
{
    /// <summary>Guards the work that waits.</summary>
    private readonly Lock _gate = new();

    /// <summary>The work that waits.</summary>
    private readonly Queue<IWorkItem> _waiting = [];

    /// <summary>Whether work has to wait.</summary>
    private bool _isHeld;

    /// <inheritdoc/>
    public DateTimeOffset Now => inner.Now;

    /// <inheritdoc/>
    public long Timestamp => inner.Timestamp;

    /// <inheritdoc/>
    public void Schedule(IWorkItem item)
    {
        lock (_gate)
        {
            if (_isHeld)
            {
                _waiting.Enqueue(item);
                return;
            }
        }

        inner.Schedule(item);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Schedule(IWorkItem item, long dueTimestamp) => inner.Schedule(item, dueTimestamp);

    /// <summary>Lets new work wait.</summary>
    internal void Hold()
    {
        lock (_gate)
        {
            _isHeld = true;
        }
    }

    /// <summary>Carries out the work that waits, on the thread of the caller.</summary>
    /// <returns>How much it was.</returns>
    internal int Release()
    {
        lock (_gate)
        {
            _isHeld = false;
        }

        var count = 0;
        for (; _waiting.TryDequeue(out var item); count++)
        {
            item.Execute();
        }

        return count;
    }
}
