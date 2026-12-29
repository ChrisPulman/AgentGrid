// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Browser;

/// <summary>Defines the HTTPS document destinations used by interactive repository sign-in.</summary>
internal static class RepositoryBrowserAddress
{
    /// <summary>Checks exact provider hosts and the Azure DevOps organization suffix.</summary>
    /// <param name="address">Requested document address.</param>
    /// <returns>Whether this provider can participate in a user-only sign-in session.</returns>
    internal static bool Permitted(Uri address) => BrowserAddress.Permitted(address)
        && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort
        && (address.IdnHost is "github.com" or "dev.azure.com" or "login.microsoftonline.com"
            or "login.live.com" or "login.windows.net"
            or "aex.dev.azure.com"
            || address.IdnHost.EndsWith(".visualstudio.com", StringComparison.Ordinal));
}
