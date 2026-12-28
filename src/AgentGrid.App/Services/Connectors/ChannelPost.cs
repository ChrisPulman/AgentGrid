// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Connectors;

/// <summary>A message from the selected service.</summary>
/// <param name="EventId">Provider event identifier.</param>
/// <param name="ThreadId">Provider conversation.</param>
/// <param name="Sender">Allowed principal or Sheets range.</param>
/// <param name="Text">Untrusted body.</param>
internal sealed record ChannelPost(string EventId, string ThreadId, string Sender, string Text);
