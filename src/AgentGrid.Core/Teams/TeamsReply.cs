// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Teams;

/// <summary>A text update with an optional permission card.</summary>
/// <param name="Text">Plain text for Teams.</param>
/// <param name="Approval">Random single-question ticket.</param>
/// <param name="Detail">Reviewed permission summary.</param>
internal sealed record TeamsReply(string Text, string Approval = "", string Detail = "");
