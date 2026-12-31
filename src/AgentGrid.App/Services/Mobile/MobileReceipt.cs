// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Mobile;

/// <summary>Records an order before it can affect desktop state.</summary>
/// <param name="DeviceId">Authenticated device.</param>
/// <param name="OrderId">Stable order identifier.</param>
/// <param name="TaskId">Target conversation.</param>
/// <param name="Digest">Payload digest for replay checks.</param>
/// <param name="Complete">Whether the Master confirmed acceptance.</param>
internal sealed record MobileReceipt(string DeviceId, Guid OrderId, Guid TaskId, string Digest, bool Complete)
{
    /// <summary>Gets the confirmed safe delivery description.</summary>
    public string Text { get; init; } = string.Empty;
}
