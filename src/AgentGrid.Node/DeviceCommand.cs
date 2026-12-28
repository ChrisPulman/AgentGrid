// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Node;

/// <summary>Identifies one paired device without exposing an authentication secret.</summary>
internal static class DeviceCommand
{
    /// <summary>Lists registrations and live transports.</summary>
    /// <param name="folder">Local node profile.</param>
    /// <param name="output">Owner console.</param>
    /// <returns>Success.</returns>
    internal static async Task<int> ListAsync(string folder, TextWriter output)
    {
        foreach (var master in new NodeStore(folder).LoadMasters())
        {
            var id = Secrets.DeviceId(master.TokenHash);
            var transport = DevicePresence.Read(folder, master.TokenHash);
            var name = master.Name.ReplaceLineEndings(" ");
            await output.WriteLineAsync($"{id}  {name}, paired {master.PairedAt.ToString("u", CultureInfo.InvariantCulture)}  {transport}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Revokes one unambiguous device by registration ID or unique display name.</summary>
    /// <param name="folder">Local node profile.</param>
    /// <param name="args">Device selector.</param>
    /// <param name="output">Owner console.</param>
    /// <returns>Zero when exactly one device was revoked.</returns>
    internal static async Task<int> RevokeAsync(string folder, string[] args, TextWriter output)
    {
        var store = new NodeStore(folder);
        var masters = store.LoadMasters();
        var matches = args switch
        {
            ["--device", var id] => Array.FindAll(masters, item => string.Equals(Secrets.DeviceId(item.TokenHash), id, StringComparison.OrdinalIgnoreCase)),
            [var name] when !string.IsNullOrWhiteSpace(name) && name != "--device" => Array.FindAll(masters, item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)),
            _ => [],
        };
        if (matches.Length != 1)
        {
            await output.WriteLineAsync("No unique device matched. Run masters, then revoke --device ID.").ConfigureAwait(false);
            return Program.Failure;
        }

        store.SaveMasters(Array.FindAll(masters, item => item != matches[0]));
        await output.WriteLineAsync("Removed 1.").ConfigureAwait(false);
        return 0;
    }
}
