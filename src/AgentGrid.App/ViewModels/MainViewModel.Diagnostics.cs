// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Diagnostics;

namespace AgentGrid.App.ViewModels;

/// <summary>Exposes local diagnostic snapshots and an optional unsent investigation.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Ephemeral timing counters for this Master instance.</summary>
    private readonly TimingTrace _timing = new(TimeProvider.System);

    /// <summary>Creates an isolated review tied to the current fleet.</summary>
    /// <param name="issue">Prepares a draft outside the Master after approval.</param>
    /// <returns>A fresh report.</returns>
    internal DiagnosticsViewModel Diagnostics(Func<string, Task<bool>> issue) =>
        new(() => [.. Hosts], _timing, StageInvestigation, issue);

    /// <summary>Stages a task only if there is no other unsent draft or explicit routing choice.</summary>
    /// <param name="text">Investigation instructions and redacted evidence.</param>
    /// <returns>Whether staging succeeded.</returns>
    private bool StageInvestigation(string text)
    {
        if (IsSending || Composer.HasDraft || NextAccount is not null || Composer.IsGoal)
        {
            return false;
        }

        StartNew();
        Composer.Prompt = text;
        Settings.Close();
        return true;
    }
}
