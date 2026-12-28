// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Credentials;

/// <summary>An owner-approved reference without a secret value.</summary>
/// <param name="Name">Reserved environment variable.</param>
/// <param name="Source">Trusted credential provider.</param>
/// <param name="Reference">Opaque provider reference.</param>
/// <param name="Expires">Absolute expiration time.</param>
internal sealed record SecretGrant(string Name, string Source, string Reference, DateTimeOffset Expires);
