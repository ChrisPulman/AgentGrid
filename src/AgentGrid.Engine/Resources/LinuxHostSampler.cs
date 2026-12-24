// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Engine.Resources;

/// <summary>Reads the load of a Linux host from procfs. The files stay open, so a reading allocates nothing.</summary>
internal sealed class LinuxHostSampler : IHostSampler, IDisposable
{
    /// <summary>Enough room for the first lines of either file.</summary>
    private const int BufferSize = 2048;

    /// <summary>The columns of a processor line that count: guest time is already part of user time.</summary>
    private const int CpuColumns = 8;

    /// <summary>The column that holds idle time.</summary>
    private const int IdleColumn = 3;

    /// <summary>The column that holds time spent waiting for disks, which is idle time too.</summary>
    private const int WaitColumn = 4;

    /// <summary>The bytes in a kibibyte.</summary>
    private const long Kibibyte = 1024;

    /// <summary>The processor counters.</summary>
    private readonly SafeFileHandle _cpu = File.OpenHandle("/proc/stat");

    /// <summary>The memory counters.</summary>
    private readonly SafeFileHandle _memory = File.OpenHandle("/proc/meminfo");

    /// <inheritdoc/>
    public HostSample Read()
    {
        Span<byte> buffer = stackalloc byte[BufferSize];
        var (idle, total) = ParseCpu(buffer[..RandomAccess.Read(_cpu, buffer, 0)]);
        var text = buffer[..RandomAccess.Read(_memory, buffer, 0)];
        return new(idle, total, ParseMemory(text, "MemTotal:"u8), ParseMemory(text, "MemAvailable:"u8));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _cpu.Dispose();
        _memory.Dispose();
    }

    /// <summary>Adds up the first line of /proc/stat.</summary>
    /// <param name="text">The file.</param>
    /// <returns>The idle and total time.</returns>
    internal static (long Idle, long Total) ParseCpu(ReadOnlySpan<byte> text)
    {
        var rest = text["cpu"u8.Length..];
        var idle = 0L;
        var total = 0L;
        for (var column = 0; column < CpuColumns; column++)
        {
            rest = rest.TrimStart((byte)' ');
            if (!Utf8Parser.TryParse(rest, out long value, out var used))
            {
                break;
            }

            rest = rest[used..];
            total += value;
            idle += column is IdleColumn or WaitColumn ? value : 0;
        }

        return (idle, total);
    }

    /// <summary>Finds a line of /proc/meminfo.</summary>
    /// <param name="text">The file.</param>
    /// <param name="name">The start of the line.</param>
    /// <returns>The value in bytes.</returns>
    internal static long ParseMemory(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name)
    {
        var start = text.IndexOf(name);
        return start >= 0 && Utf8Parser.TryParse(text[(start + name.Length)..].TrimStart((byte)' '), out long value, out _)
            ? value * Kibibyte
            : 0;
    }
}
