// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Remembers a pinned Master and this device's credential.</summary>
/// <param name="Host">Master address.</param>
/// <param name="Port">Master port.</param>
/// <param name="Fingerprint">Pinned server identity.</param>
/// <param name="Token">Private credential.</param>
/// <param name="DeviceId">Registered device identifier.</param>
internal sealed record MobileEndpoint(string Host, int Port, string Fingerprint, string Token, string DeviceId);
