// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Teams;

namespace AgentGrid.App.ViewModels;

/// <summary>Readable summary of one explicit project grant.</summary>
/// <param name="Grant">Explicit authorization.</param>
/// <param name="ProjectName">Readable project name.</param>
internal sealed record TeamsGrantRow(TeamsGrant Grant, string ProjectName)
{
    /// <summary>Gets the authorized Entra object ID.</summary>
    public string User => Grant.User.ToString();

    /// <summary>Gets the granted permissions and chat scope.</summary>
    public string Permissions
    {
        get
        {
            List<string> permissions = [];
            AddPermission(permissions, Grant.Start, "Start");
            AddPermission(permissions, Grant.Steer, "Steer");
            AddPermission(permissions, Grant.Approve, "Approvals");
            AddPermission(permissions, Grant.Results, "Results");
            AddPermission(permissions, Grant.Memory, "Memory");
            permissions.Add(Grant.Channels ? "Channels allowed" : "Personal chat only");
            return string.Join(" · ", permissions);
        }
    }

    /// <summary>Adds a permission label when explicitly granted.</summary>
    /// <param name="items">Labels.</param>
    /// <param name="granted">Permission flag.</param>
    /// <param name="label">Readable label.</param>
    private static void AddPermission(List<string> items, bool granted, string label)
    {
        if (granted)
        {
            items.Add(label);
        }
    }
}
