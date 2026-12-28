// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Automation;

/// <summary>User-approved trigger and task settings.</summary>
/// <param name="Name">Display label.</param>
/// <param name="Prompt">Trusted task instructions.</param>
/// <param name="Trigger">Cron or GitHub event.</param>
/// <param name="Cron">Schedule expression.</param>
/// <param name="Zone">Time zone identifier.</param>
/// <param name="Repository">Allowed GitHub repository.</param>
/// <param name="Action">Exact GitHub action.</param>
/// <param name="Check">Required check name.</param>
/// <param name="Reuse">Continue the last successful conversation.</param>
/// <param name="RequireClean">Require an unchanged checkout.</param>
/// <param name="Secret">Private webhook signing secret.</param>
internal sealed record AutomationRule(
    string Name,
    string Prompt,
    string Trigger,
    string Cron,
    string Zone,
    string Repository,
    string Action,
    string Check,
    bool Reuse,
    bool RequireClean,
    string Secret)
{
    /// <summary>Returns the display label without exposing credentials.</summary>
    /// <returns>Route name.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public override string ToString() => Name;
}
