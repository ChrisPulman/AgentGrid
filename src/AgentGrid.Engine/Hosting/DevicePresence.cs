// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Hosting;

/// <summary>Shares short-lived, authenticated device presence with local owner programs.</summary>
internal static class DevicePresence
{
    /// <summary>The private snapshot name.</summary>
    internal const string FileName = "device-presence.txt";

    /// <summary>The timestamp and process identity lines before device entries.</summary>
    private const int HeaderLines = 2;

    /// <summary>Reads a paired device's current transport without exposing credentials or addresses.</summary>
    /// <param name="nodeFolder">The node profile.</param>
    /// <param name="tokenHash">The paired credential hash.</param>
    /// <param name="timeProvider">The clock, or the system clock.</param>
    /// <returns>The authenticated transport, or offline.</returns>
    internal static string Read(string nodeFolder, string tokenHash, TimeProvider? timeProvider = null)
    {
        try
        {
            var lines = Encoding.UTF8.GetString(PrivateFile.Read(Path.Combine(nodeFolder, FileName))).Split('\n');
            if (!IsFresh(lines, timeProvider ?? TimeProvider.System))
            {
                return "Offline";
            }

            foreach (var line in lines.AsSpan(HeaderLines))
            {
                var parts = line.Split('|');
                if (Matches(parts, tokenHash))
                {
                    return $"Connected · {parts[1]}";
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine(exception.Message);
        }

        return "Offline";
    }

    /// <summary>Checks snapshot expiration and writer identity.</summary>
    /// <param name="lines">The snapshot.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <returns>Whether it remains current.</returns>
    private static bool IsFresh(string[] lines, TimeProvider timeProvider) => lines.Length > HeaderLines
        && long.TryParse(lines[0], CultureInfo.InvariantCulture, out var expires)
        && expires >= timeProvider.GetUtcNow().Ticks && IsRunning(lines[1]);

    /// <summary>Matches only a known transport belonging to the requested device.</summary>
    /// <param name="parts">The device entry.</param>
    /// <param name="hash">The requested identity.</param>
    /// <returns>Whether the entry matches.</returns>
    private static bool Matches(string[] parts, string hash) => parts.Length == HeaderLines && Secrets.AreEqual(parts[0], hash) && IsTransport(parts[1]);

    /// <summary>Checks the process identity to reject snapshots left by crashed or reused processes.</summary>
    /// <param name="identity">The process number and creation time.</param>
    /// <returns>Whether its writer still exists.</returns>
    private static bool IsRunning(string identity)
    {
        var parts = identity.Split('|');
        if (parts.Length != 2 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var id)
            || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out var started))
        {
            return false;
        }

        using var process = Process.GetProcessById(id);
        return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == started;
    }

    /// <summary>Accepts only the transport labels written by the node.</summary>
    /// <param name="transport">The label.</param>
    /// <returns>Whether it is known.</returns>
    private static bool IsTransport(string transport) => transport is "Loopback TCP + TLS" or "Private TCP + TLS" or "Direct TCP + TLS" or "Relay + TLS";
}
