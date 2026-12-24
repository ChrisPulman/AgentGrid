// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>Records a pairing code that has not been used yet.</summary>
/// <param name="CodeHash">The hash of the code.</param>
/// <param name="ExpiresAt">When the code stops working.</param>
internal sealed record PairingOffer(string CodeHash, DateTimeOffset ExpiresAt);
