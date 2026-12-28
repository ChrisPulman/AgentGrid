// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Excludes concurrent sessions across AgentGrid processes in the same login session.</summary>
internal static class DeviceReservation
{
    /// <summary>Reserves a target by keeping the first named handle alive without thread-affine ownership.</summary>
    /// <param name="id">Platform and exact device identifier.</param>
    /// <returns>The reservation, or null when another session holds it.</returns>
    internal static IDisposable? TryAcquire(string id)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
        var handle = new Mutex(false, $"AgentGrid-TestDevice-{key}", out var created);
        if (created)
        {
            return handle;
        }

        handle.Dispose();
        return null;
    }
}
