// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.Services;

/// <summary>Pairs other computers with this master.</summary>
internal static class Pairing
{
    /// <summary>How long the other computer may take.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Pairs a computer with its long code.</summary>
    /// <param name="ticket">The code.</param>
    /// <param name="add">Adds the computer to the grid.</param>
    /// <returns>How it went, and whether it was added.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<(string Message, bool IsDone)> AddAsync(PairingTicket ticket, Action<SavedHost> add) => RunAsync(add, async cancellationToken =>
    {
        var (acceptance, address) = await NodeConnector.PairAsync(ticket, cancellationToken);
        return Create(acceptance, address, ticket.Port, ticket.Fingerprint);
    });

    /// <summary>Pairs a computer that was found in the local network.</summary>
    /// <param name="neighbor">The computer.</param>
    /// <param name="code">The short code it shows.</param>
    /// <param name="add">Adds the computer to the grid.</param>
    /// <returns>How it went, and whether it was added.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<(string Message, bool IsDone)> AddAsync(Neighbor neighbor, string code, Action<SavedHost> add) => RunAsync(add, async cancellationToken =>
        Create(await NodeConnector.PairAsync(neighbor, code, cancellationToken), neighbor.Address, neighbor.Port, neighbor.Fingerprint));

    /// <summary>Describes a computer that was just paired.</summary>
    /// <param name="acceptance">What it answered.</param>
    /// <param name="address">The address that worked.</param>
    /// <param name="port">Its port.</param>
    /// <param name="fingerprint">Its certificate.</param>
    /// <returns>The computer.</returns>
    private static SavedHost Create(Acceptance acceptance, string address, int port, string fingerprint)
    {
        var node = acceptance.Node;
        return new(node.Id, node.Name, address, port, fingerprint, acceptance.Token) { Addresses = node.Addresses, Cloud = node.Cloud };
    }

    /// <summary>Pairs a computer and adds it.</summary>
    /// <param name="add">Adds it to the grid.</param>
    /// <param name="pair">Pairs it.</param>
    /// <returns>How it went, and whether it was added.</returns>
    private static async Task<(string Message, bool IsDone)> RunAsync(Action<SavedHost> add, Func<CancellationToken, Task<SavedHost>> pair)
    {
        try
        {
            using var deadline = new CancellationTokenSource(Timeout);
            var saved = await pair(deadline.Token);
            add(saved);
            return ($"{saved.Name} was added.", true);
        }
        catch (OperationCanceledException)
        {
            return ("The other computer did not answer in time. Check that AgentGrid runs there and that its firewall lets AgentGrid in.", false);
        }
        catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or InvalidDataException)
        {
            return (exception.Message, false);
        }
    }
}
