// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Connectors;

/// <summary>An in-memory service connection.</summary>
/// <param name="Kind">Service.</param>
/// <param name="Target">Approved destination.</param>
/// <param name="Sender">Allowed principal or Sheets range.</param>
/// <param name="Credential">Session credential.</param>
internal sealed record ChannelSource(ChannelKind Kind, string Target, string Sender, string Credential)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Kind} · {Target}";
}
