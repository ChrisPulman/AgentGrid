// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.TeamsRelay;

/// <summary>Restricts token-bearing delivery to exact public-cloud Teams Connector hosts.</summary>
internal static class TeamsServiceUrl
{
    /// <summary>The permitted TLS port.</summary>
    private const int HttpsPort = 443;

    /// <summary>Checks scheme, credentials, port and exact destination host.</summary>
    /// <param name="value">The activity service URL.</param>
    /// <returns>Whether the destination belongs to the supported Teams cloud.</returns>
    internal static bool IsAllowed(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Port == HttpsPort
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        && (uri.IdnHost == "smba.trafficmanager.net" || uri.IdnHost == "smba.infra.teams.microsoft.com");
}
