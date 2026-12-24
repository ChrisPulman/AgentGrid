// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Carries the credentials a master presents first.</summary>
/// <param name="Version">The protocol version the master speaks.</param>
/// <param name="IsPairing">Whether the credential is a one-time pairing code rather than a token.</param>
/// <param name="Credential">The pairing code or token.</param>
/// <param name="MasterName">The master's display name.</param>
/// <param name="LinkId">What stays the same when the master connects again.</param>
internal sealed record Greeting(
    int Version,
    bool IsPairing,
    string Credential,
    string MasterName,
    Guid LinkId);
