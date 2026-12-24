// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Remembers the calls that a host has not answered yet.</summary>
internal sealed class CallTable
{
    /// <summary>The open calls by number.</summary>
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<byte[]>> _open = [];

    /// <summary>The number of the last call.</summary>
    private uint _last;

    /// <summary>Remembers a new call.</summary>
    /// <param name="id">The number of the call.</param>
    /// <returns>A task that ends with the reply.</returns>
    internal Task<byte[]> Add(out uint id)
    {
        id = Interlocked.Increment(ref _last);
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _open[id] = completion;
        return completion.Task;
    }

    /// <summary>Forgets a call.</summary>
    /// <param name="id">The number of the call.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Remove(uint id) => _ = _open.TryRemove(id, out _);

    /// <summary>Completes a call.</summary>
    /// <param name="payload">The reply.</param>
    internal void Complete(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        if (!_open.TryRemove(reader.ReadVarint(), out var completion))
        {
            return;
        }

        var problem = reader.ReadString();
        _ = problem.Length == 0
            ? completion.TrySetResult(reader.ReadRest().ToArray())
            : completion.TrySetException(new InvalidOperationException(problem));
    }

    /// <summary>Ends all calls because the link is lost.</summary>
    internal void Abandon()
    {
        foreach (var (id, _) in _open)
        {
            if (_open.TryRemove(id, out var completion))
            {
                _ = completion.TrySetException(new IOException("The connection to the host was lost."));
            }
        }
    }
}
