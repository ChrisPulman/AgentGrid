// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.TestDevices;

/// <summary>Owns a connected application test device.</summary>
internal interface IDeviceSession : IAsyncDisposable
{
    /// <summary>Applies a bounded gesture or requests a screenshot.</summary>
    /// <param name="command">Validated operation.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>PNG data for frames, otherwise no bytes.</returns>
    Task<byte[]> ExecuteAsync(string command, CancellationToken token);
}
