// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Automation;

/// <summary>A bounded GitHub delivery received on a configured route.</summary>
/// <param name="RouteId">Configured route identity.</param>
/// <param name="Delivery">GitHub delivery UUID.</param>
/// <param name="Event">GitHub event header.</param>
/// <param name="Signature">GitHub SHA256 signature header.</param>
/// <param name="Body">Exact signed request bytes.</param>
internal sealed record HookRequest(Guid RouteId, string Delivery, string Event, string Signature, byte[] Body);
