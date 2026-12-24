// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Describes a host for the other hosts of a grid.</summary>
/// <param name="HostId">The host.</param>
/// <param name="Name">Its name.</param>
/// <param name="Addresses">Where other machines may reach it.</param>
/// <param name="Port">Its port.</param>
/// <param name="Fingerprint">Its certificate.</param>
internal sealed record GridHost(
    Guid HostId,
    string Name,
    string[] Addresses,
    int Port,
    string Fingerprint);
