// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Tells a host how to reach another host and how to recognize it.</summary>
/// <param name="HostId">The other host.</param>
/// <param name="Name">Its name.</param>
/// <param name="Addresses">Where it may be reached.</param>
/// <param name="Port">Its port.</param>
/// <param name="Fingerprint">Its certificate.</param>
/// <param name="Token">The secret to show to it.</param>
/// <param name="TrustHash">The hash of the secret it shows in return.</param>
internal sealed record GridMember(
    Guid HostId,
    string Name,
    string[] Addresses,
    int Port,
    string Fingerprint,
    string Token,
    string TrustHash);
