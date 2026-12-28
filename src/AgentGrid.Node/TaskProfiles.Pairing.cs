// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;

namespace AgentGrid.Node;

/// <summary>Pairs independent CLI credentials without reading desktop settings.</summary>
internal static partial class TaskProfiles
{
    /// <summary>Checks pairing options before reading a one-use ticket.</summary>
    /// <param name="values">Command options.</param>
    /// <exception cref="ArgumentException">An option is invalid.</exception>
    private static void ValidatePair(Dictionary<string, string> values)
    {
        foreach (var key in values.Keys)
        {
            if (key is not (NameOption or RelayPortOption))
            {
                throw new ArgumentException("Pair accepts --name and an optional --relay-port.");
            }
        }

        if (values.TryGetValue(RelayPortOption, out var port)
            && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > ushort.MaxValue))
        {
            throw new ArgumentException("Supply a relay port from 1 to 65535.");
        }
    }

    /// <summary>Exchanges a complete ticket for one durable credential.</summary>
    /// <param name="store">Private profile store.</param>
    /// <param name="data">Current snapshot.</param>
    /// <param name="name">New environment identity.</param>
    /// <param name="values">Validated options.</param>
    /// <param name="input">Ticket source.</param>
    /// <param name="cancellationToken">Stops pairing.</param>
    /// <returns>The replacement snapshot.</returns>
    /// <exception cref="ArgumentException">The name exists or the ticket is invalid.</exception>
    /// <exception cref="IOException">Credential storage is occupied.</exception>
    private static async Task<TaskProfilesData> PairAsync(
        TaskProfilesStore store,
        TaskProfilesData data,
        string name,
        Dictionary<string, string> values,
        TextReader input,
        CancellationToken cancellationToken)
    {
        var path = store.CredentialPath(name);
        if (Array.Exists(data.Environments, item => item.Name == name) || File.Exists(path))
        {
            throw new ArgumentException("Choose an unused environment name.");
        }

        var ticket = await ReadTicketAsync(input, cancellationToken).ConfigureAwait(false);
        var relayPort = values.TryGetValue(RelayPortOption, out var port) ? int.Parse(port, CultureInfo.InvariantCulture) : 0;
        PrivateFile.CreateFolder(Path.GetDirectoryName(path)!);
        var (acceptance, host) = await NodeConnector.PairAsync(ticket, relayPort, cancellationToken).ConfigureAwait(false);
        var endpoint = new NodeEndpoint([host, .. Array.FindAll(ticket.Hosts, value => value != host)], ticket.Port, ticket.Fingerprint, acceptance.Token) { RelayPort = relayPort };
        if (!PrivateFile.TryCreate(path, JsonSerializer.SerializeToUtf8Bytes(endpoint, TaskJsonContext.Default.NodeEndpoint)))
        {
            throw new IOException("The managed credential file already exists.");
        }

        var profile = new TaskEnvironmentProfile(name, path) { Managed = true, DeviceId = Secrets.DeviceId(Secrets.Hash(acceptance.Token)) };
        var next = data with { Environments = [.. data.Environments, profile] };
        try
        {
            store.Save(next);
            return next;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>Reads one bounded ticket line, accepting end of input as a terminator.</summary>
    /// <param name="input">Ticket source.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The parsed complete ticket.</returns>
    /// <exception cref="ArgumentException">The ticket is invalid or oversized.</exception>
    private static async Task<PairingTicket> ReadTicketAsync(TextReader input, CancellationToken cancellationToken)
    {
        const int maximum = 16_384;
        var buffer = new char[maximum + 1];
        var length = 0;
        while (length <= maximum)
        {
            var read = await input.ReadAsync(buffer.AsMemory(length, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0 || buffer[length] == '\n')
            {
                break;
            }

            length++;
        }

        if (length > maximum || !PairingTicket.TryParse(new(buffer, 0, length), out var ticket))
        {
            throw new ArgumentException("Supply one complete agentgrid ticket through stdin.");
        }

        return ticket;
    }
}
