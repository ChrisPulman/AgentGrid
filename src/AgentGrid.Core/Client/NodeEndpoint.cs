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
    string Token);
