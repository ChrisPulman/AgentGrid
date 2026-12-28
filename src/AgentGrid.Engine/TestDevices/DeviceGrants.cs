// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Stores explicit node owner approval for test device access.</summary>
internal static class DeviceGrants
{
    /// <summary>Independent grants for mobile device sessions.</summary>
    private static readonly HostConsent _consent = new("test-device-consents");

    /// <summary>Updates the node owner's decision.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="masterName">Paired name or empty for local access.</param>
    /// <param name="allowed">Whether to grant access.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Set(string node, string masterName, bool allowed) => _consent.Set(node, masterName, allowed);

    /// <summary>Checks current device access.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Master identity.</param>
    /// <returns>Whether access remains active.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Allows(string node, string hash) => _consent.Allows(node, hash);
}
