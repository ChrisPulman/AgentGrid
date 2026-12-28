// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;

namespace AgentGrid.Engine.Browser;

/// <summary>Validates an explicitly entered workspace page before granting a tab its origin.</summary>
internal static class BrowserAddress
{
    /// <summary>Bound on an entered URL.</summary>
    private const int MaxUrl = 8_192;

    /// <summary>Parses only literal loopback HTTP or HTTPS URLs without user information.</summary>
    /// <param name="text">An absolute address entered by the user.</param>
    /// <returns>The canonical address.</returns>
    /// <exception cref="ArgumentException">The address cannot be granted.</exception>
    internal static Uri Parse(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !Permitted(uri))
        {
            throw new ArgumentException("Enter a loopback HTTP address or an HTTPS address without credentials.", nameof(text));
        }

        return uri;
    }

    /// <summary>Identifies local development pages, excluding names that merely resemble localhost.</summary>
    /// <param name="uri">Absolute page address.</param>
    /// <returns>Whether this page can stay local.</returns>
    internal static bool Local(Uri uri) => uri.IdnHost == "localhost" || (IPAddress.TryParse(uri.IdnHost, out var ip) && IPAddress.IsLoopback(ip));

    /// <summary>Checks parsed addresses before granting navigation.</summary>
    /// <param name="uri">Proposed destination.</param>
    /// <returns>Whether an owner can grant this origin.</returns>
    internal static bool Permitted(Uri uri) => uri.IsAbsoluteUri && uri.UserInfo.Length == 0 && uri.Host.Length != 0 && uri.Port > 0
        && uri.OriginalString.Length <= MaxUrl && !uri.OriginalString.Contains('\\')
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && Local(uri)));

    /// <summary>Checks the precise scheme, canonical host and effective port.</summary>
    /// <param name="origin">Immutable tab scope.</param>
    /// <param name="address">Requested destination.</param>
    /// <returns>Whether this navigation belongs to the same origin.</returns>
    internal static bool Matches(Uri origin, Uri address) => Permitted(address) && origin.Scheme == address.Scheme && origin.IdnHost == address.IdnHost && origin.Port == address.Port;
}
