// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>Supported issue services.</summary>
internal enum TrackerKind
{
    /// <summary>GitHub Projects v2.</summary>
    GitHub = 0,

    /// <summary>Linear team.</summary>
    Linear = 1,

    /// <summary>Atlassian-hosted Jira.</summary>
    JiraCloud = 2,

    /// <summary>Self-managed Jira.</summary>
    JiraServer = 3,
}
