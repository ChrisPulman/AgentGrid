// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Stable command exit codes.</summary>
internal static class TaskExit
{
    /// <summary>Invalid command or configuration.</summary>
    internal const int Usage = 2;

    /// <summary>Rejected credentials.</summary>
    internal const int Authentication = 3;

    /// <summary>Unconfirmed operation.</summary>
    internal const int Transport = 4;

    /// <summary>Unknown task.</summary>
    internal const int Unknown = 5;

    /// <summary>Pending human input.</summary>
    internal const int Question = 6;
}
