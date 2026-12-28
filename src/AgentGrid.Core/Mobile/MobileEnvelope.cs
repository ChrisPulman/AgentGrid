// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Carries a credential and a bounded mobile request over pinned TLS.</summary>
/// <param name="Token">Private credential.</param>
/// <param name="Request">Selected operation.</param>
internal sealed record MobileEnvelope(string Token, MobileRequest Request);
