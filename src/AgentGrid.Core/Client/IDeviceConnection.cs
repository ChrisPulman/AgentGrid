// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>One exclusive connection to a paired application test device.</summary>
internal interface IDeviceConnection : IAsyncDisposable
{
    /// <summary>Executes a device command.</summary>
    /// <param name="command">Screenshot, rotation or gesture.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>The captured image for a frame request.</returns>
    Task<byte[]> ExecuteAsync(string command, CancellationToken token);
}
