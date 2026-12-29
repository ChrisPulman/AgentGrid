// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node.Service;

/// <summary>The independent options stored in the administrator-protected service command.</summary>
/// <param name="UserSid">The exact owner identifier.</param>
/// <param name="IsAdministrator">Whether agents receive the owner's administrator rights.</param>
/// <param name="IsHeadless">Whether agents stay outside interactive sessions.</param>
internal sealed record ServiceConfiguration(string UserSid, bool IsAdministrator, bool IsHeadless)
{
    /// <summary>Gets whether launching into the owner's interactive session is allowed.</summary>
    internal bool UseInteractiveSession => !IsHeadless;

    /// <summary>Reads a service command, optionally requiring an exact owner.</summary>
    /// <param name="description">The service configuration or command.</param>
    /// <param name="userSid">The expected owner, or empty for any owner.</param>
    /// <returns>The options, or null for an unrecognized command or another owner.</returns>
    internal static ServiceConfiguration? Read(string description, string userSid)
    {
        foreach (var line in description.EnumerateLines())
        {
            var marker = line.IndexOf(" service ", StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            var parts = line[(marker + " service ".Length)..].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || !parts[0].StartsWith("S-1-", StringComparison.Ordinal) || (userSid.Length > 0 && parts[0] != userSid))
            {
                continue;
            }

            var administrator = false;
            var headless = false;
            var valid = true;
            foreach (var part in parts.AsSpan(1))
            {
                switch (part)
                {
                    case "administrator" when !administrator:
                        {
                            administrator = true;
                            break;
                        }

                    case "headless" when !headless:
                        {
                            headless = true;
                            break;
                        }

                    default:
                        {
                            valid = false;
                            break;
                        }
                }
            }

            if (valid)
            {
                return new(parts[0], administrator, headless);
            }
        }

        return null;
    }

    /// <summary>Builds a service command while retaining both options independently.</summary>
    /// <param name="program">The executable.</param>
    /// <returns>The command.</returns>
    internal string CreateCommand(string program) => $"\"{program}\" service {UserSid}{(IsAdministrator ? " administrator" : string.Empty)}{(IsHeadless ? " headless" : string.Empty)}";

    /// <summary>Whether an existing away node should move to a signed-in owner's session.</summary>
    /// <param name="isAway">Whether the node runs outside a session.</param>
    /// <param name="isSignedIn">Whether the owner is signed in.</param>
    /// <returns>Whether to signal a move.</returns>
    internal bool ShouldSwitch(bool isAway, bool isSignedIn) => !IsHeadless && isAway && isSignedIn;
}
