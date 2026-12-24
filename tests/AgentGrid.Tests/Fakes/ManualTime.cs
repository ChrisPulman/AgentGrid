// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Tests.Fakes;

/// <summary>Is a clock that only moves when a test says so.</summary>
internal sealed class ManualTime : TimeProvider
{
    /// <summary>The time that has passed.</summary>
    private TimeSpan _now = TimeSpan.FromHours(1);

    /// <inheritdoc/>
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc/>
    public override long GetTimestamp() => _now.Ticks;

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + _now;

    /// <summary>Moves the clock.</summary>
    /// <param name="time">How far.</param>
    internal void Advance(TimeSpan time) => _now += time;
}
