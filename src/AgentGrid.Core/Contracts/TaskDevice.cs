// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace AgentGrid.Core.Contracts;

/// <summary>Selects an emulator on one execution host, independently of the user's host.</summary>
/// <param name="HostId">The host that owns the emulator.</param>
/// <param name="TargetId">The exact Android emulator or iOS virtual device identifier, or auto for automatic selection.</param>
internal sealed record TaskDevice(Guid HostId, string TargetId)
{
    /// <summary>Excludes physical phones and remote adb transports.</summary>
    /// <param name="id">Platform target identity.</param>
    /// <returns>Whether the target is a local emulator.</returns>
    internal static bool IsVirtual(string id)
    {
        const string android = "android:emulator-";
        const string ios = "ios:";
        return (id.StartsWith(android, StringComparison.Ordinal)
            && ushort.TryParse(id.AsSpan(android.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port != 0)
            || (id.StartsWith(ios, StringComparison.Ordinal) && Guid.TryParseExact(id.AsSpan(ios.Length), "D", out _));
    }
}
