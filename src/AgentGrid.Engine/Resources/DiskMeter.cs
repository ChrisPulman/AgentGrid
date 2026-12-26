// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Resources;

/// <summary>Watches the drives that agents write to.</summary>
/// <param name="sampler">Reads the drives.</param>
internal sealed class DiskMeter(IHostSampler sampler)
{
    /// <summary>The bytes in a gigabyte.</summary>
    private const long Gigabyte = 1L << 30;

    /// <summary>The free space below which the user hears of it. A build or a package cache takes some gigabytes.</summary>
    private const long LowSpace = 10 * Gigabyte;

    /// <summary>The same for a small drive, as a part of its size.</summary>
    private const int LowShare = 10;

    /// <summary>The free space below which no agent works. A system without any space can lose more than a task.</summary>
    private const long FullSpace = 2 * Gigabyte;

    /// <summary>The same for a small drive, as a part of its size.</summary>
    private const int FullShare = 50;

    /// <summary>How much more must be free before agents work again, in percent. Otherwise they would stop and start all the time.</summary>
    private const int Recovery = 150;

    /// <summary>All of something in percent.</summary>
    private const int Whole = 100;

    /// <summary>The last state.</summary>
    private DiskState _last;

    /// <summary>Finds the drive with the least room.</summary>
    /// <param name="folders">The folders that agents write to.</param>
    /// <returns>The drive.</returns>
    internal DiskSpace Read(IEnumerable<string> folders)
    {
        var worst = default(DiskSpace);
        foreach (var folder in folders)
        {
            if (folder.Length == 0 || sampler.ReadDisk(folder) is not { Total: > 0 } disk)
            {
                continue;
            }

            var state = Rate(disk.Total, disk.Free);
            if (worst.Total == 0 || state > worst.State || (state == worst.State && disk.Free < worst.Free))
            {
                worst = new(disk.Total, disk.Free, state);
            }
        }

        _last = worst.State;
        return worst;
    }

    /// <summary>Rates the room on a drive.</summary>
    /// <param name="total">Its size.</param>
    /// <param name="free">What is free.</param>
    /// <returns>What that means.</returns>
    private DiskState Rate(long total, long free)
    {
        var full = Math.Min(FullSpace, total / FullShare);
        if (free < (_last == DiskState.Full ? full * Recovery / Whole : full))
        {
            return DiskState.Full;
        }

        return free < Math.Min(LowSpace, total / LowShare) ? DiskState.Low : DiskState.Fine;
    }
}
