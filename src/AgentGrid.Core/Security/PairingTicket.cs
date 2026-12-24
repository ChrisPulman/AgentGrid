// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Security;

/// <summary>Holds what a master needs to reach and trust a new node, written as one line that can be copied.</summary>
/// <param name="Host">The node's address.</param>
/// <param name="Port">The node's port.</param>
/// <param name="Code">The one-time code.</param>
/// <param name="Fingerprint">The fingerprint of the node's certificate.</param>
internal sealed record PairingTicket(
    string Host,
    int Port,
    string Code,
    string Fingerprint)
{
    /// <summary>The start of every ticket.</summary>
    private const string Scheme = "agentgrid://";

    /// <summary>The character that separates the address from the secrets.</summary>
    private const char SecretMark = '#';

    /// <summary>The character that separates the two secrets.</summary>
    private const char SecretSeparator = '.';

    /// <summary>Writes the ticket as one line.</summary>
    /// <returns>The line to copy.</returns>
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Scheme}{(Host.Contains(':') ? $"[{Host}]" : Host)}:{Port}{SecretMark}{Code}{SecretSeparator}{Fingerprint}");

    /// <summary>Parses a ticket.</summary>
    /// <param name="text">The text a person pasted.</param>
    /// <param name="ticket">The ticket.</param>
    /// <returns>Whether the text is a ticket.</returns>
    internal static bool TryParse(string? text, [NotNullWhen(true)] out PairingTicket? ticket)
    {
        ticket = null;
        var rest = text.AsSpan().Trim();
        if (!rest.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        rest = rest[Scheme.Length..];
        var mark = rest.IndexOf(SecretMark);
        if (mark <= 0 || !TryParseAddress(rest[..mark], out var host, out var port))
        {
            return false;
        }

        var secrets = rest[(mark + 1)..];
        var separator = secrets.IndexOf(SecretSeparator);
        if (separator <= 0 || separator == secrets.Length - 1)
        {
            return false;
        }

        ticket = new(host, port, secrets[..separator].ToString(), secrets[(separator + 1)..].ToString());
        return true;
    }

    /// <summary>Splits an address into host and port.</summary>
    /// <param name="address">The address.</param>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    /// <returns>Whether the address is valid.</returns>
    private static bool TryParseAddress(ReadOnlySpan<char> address, out string host, out int port)
    {
        host = string.Empty;
        port = ProtocolLimits.DefaultPort;
        var colon = address.LastIndexOf(':');
        var hasPort = colon > address.LastIndexOf(']') && address[..colon].IndexOf(':') < 0;
        hasPort |= colon > 0 && address[colon - 1] == ']';
        if (hasPort && !int.TryParse(address[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port))
        {
            return false;
        }

        host = (hasPort ? address[..colon] : address).Trim("[]").ToString();
        return host.Length > 0 && port is > 0 and <= ushort.MaxValue;
    }
}
