// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>An in-memory account and its exact service scope.</summary>
/// <param name="Kind">Service type.</param>
/// <param name="Target">Team, project or board.</param>
/// <param name="Secret">Transient credential. Never persist this value.</param>
/// <param name="Site">HTTPS site for Jira.</param>
/// <param name="User">Cloud login.</param>
internal sealed record TrackerAccount(TrackerKind Kind, string Target, string Secret, string Site, string User)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Kind} · {Target}";
}
