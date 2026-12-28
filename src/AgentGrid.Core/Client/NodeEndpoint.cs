// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>States how to reach a host and prove who is calling.</summary>
/// <param name="Hosts">The addresses to try in order.</param>
/// <param name="Port">The port.</param>
/// <param name="Fingerprint">The certificate the host must show.</param>
/// <param name="Token">The caller's secret.</param>
internal sealed record NodeEndpoint(
    string[] Hosts,
    int Port,
    string Fingerprint,
    string Token)
{
    /// <summary>Gets an optional local port of an authenticated relay to this pinned node.</summary>
    public int RelayPort { get; init; }

    /// <summary>Gets a value indicating whether the route must stay on the approved local forward.</summary>
    internal bool Forwarded { get; init; }

    /// <summary>Gets a value indicating whether an explicit address preference overrides automatic ordering.</summary>
    internal bool KeepOrder { get; init; }

    /// <summary>Adds addresses to try after the ones that are known already.</summary>
    /// <param name="hosts">What the host says about its addresses.</param>
    /// <returns>The endpoint with every address once.</returns>
    internal NodeEndpoint With(string[] hosts)
    {
        if (Forwarded)
        {
            return this;
        }

        List<string> all = [.. Hosts];
        foreach (var host in hosts)
        {
            if (!all.Contains(host))
            {
                all.Add(host);
            }
        }

        return this with { Hosts = [.. all] };
    }
}
