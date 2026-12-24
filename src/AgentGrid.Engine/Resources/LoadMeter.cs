// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Turns counter readings into a load that ignores short spikes.</summary>
internal sealed class LoadMeter
{
    /// <summary>The weight of the newest reading. At one reading a second this smooths over about five seconds.</summary>
    private const double NewestWeight = 0.35;

    /// <summary>The highest percentage.</summary>
    private const double Full = 100;

    /// <summary>The previous reading.</summary>
    private HostSample _last;

    /// <summary>The smoothed load, or a negative number before the first interval.</summary>
    private double _smoothed = -1;

    /// <summary>Adds a reading.</summary>
    /// <param name="sample">The reading.</param>
    /// <returns>The load.</returns>
    internal HostLoad Add(in HostSample sample)
    {
        var elapsed = sample.TotalTime - _last.TotalTime;
        if (elapsed > 0 && _last.TotalTime > 0)
        {
            var busy = Math.Clamp(Full * (1 - ((double)(sample.IdleTime - _last.IdleTime) / elapsed)), 0, Full);
            _smoothed = _smoothed < 0 ? busy : _smoothed + ((busy - _smoothed) * NewestWeight);
        }

        _last = sample;
        return new(Math.Max(_smoothed, 0), sample.TotalMemory, sample.AvailableMemory);
    }
}
