// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Tests.Fakes;

/// <summary>Waits for other threads.</summary>
internal static class Wait
{
    /// <summary>How long to wait before a test fails.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>How often to look.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(10);

    /// <summary>Waits until something is true.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that fails when time is up.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task UntilAsync(Func<bool> condition) => UntilAsync(condition, Patience);

    /// <summary>Waits until something is true.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="patience">How long to wait.</param>
    /// <returns>A task that fails when time is up.</returns>
    internal static async Task UntilAsync(Func<bool> condition, TimeSpan patience)
    {
        using var deadline = new CancellationTokenSource(patience);
        using var timer = new PeriodicTimer(_interval);
        while (!condition())
        {
            // UI predicates must keep reading live collections on the calling dispatcher.
            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }
    }
}
