// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.Services;

/// <summary>Uses the firewall of this computer.</summary>
internal sealed class SystemNetworkAccess : INetworkAccess
{
    /// <inheritdoc/>
    public Task<FirewallStatus> ReadAsync(NodeSettings settings, bool isEmbedded)
    {
        var program = isEmbedded ? Environment.ProcessPath! : NodeProgram.Find() ?? Environment.ProcessPath!;
        return FirewallReader.ReadAsync(program, isEmbedded, settings.Port, settings.IsPrivate);
    }

    /// <inheritdoc/>
    public async Task<string> OpenAsync(int port, bool isPublic)
    {
        var number = port.ToString(CultureInfo.InvariantCulture);
        string[] command = isPublic ? ["firewall", "open", number, "public"] : ["firewall", "open", number];
        return (await NodeProgram.RunAsync(command).ConfigureAwait(false)).Text;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<string> CheckNodeAsync(string folder) => NodeHost.CheckAsync(folder);
}
