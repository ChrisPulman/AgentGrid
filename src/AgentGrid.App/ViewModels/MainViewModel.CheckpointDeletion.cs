// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Replays explicit deletion even when an old task no longer appears in a host's recent list.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Removes checkpoint copies when their original host reconnects.</summary>
    private void ReplayCheckpointDeletions()
    {
        foreach (var host in Hosts)
        {
            if (!host.IsOnline)
            {
                continue;
            }

            foreach (var taskId in _settings.Deleted)
            {
                host.Link.ForgetRun(taskId);
            }
        }
    }
}
