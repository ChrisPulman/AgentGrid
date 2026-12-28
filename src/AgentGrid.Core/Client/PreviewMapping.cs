// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Describes an active loopback listener for an approved workspace service.</summary>
/// <param name="HostId">Paired node.</param>
/// <param name="HostName">Display name.</param>
/// <param name="Folder">Workspace on the node.</param>
/// <param name="RemotePort">Approved node port.</param>
/// <param name="LocalPort">Bound Master port.</param>
internal sealed record PreviewMapping(Guid HostId, string HostName, string Folder, int RemotePort, int LocalPort)
{
    /// <summary>Gets the local browser address.</summary>
    public string Url => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"http://127.0.0.1:{LocalPort}/");
}
