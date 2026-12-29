// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>The identity instructions shared by every provider and task path.</summary>
internal static class ProviderIdentity
{
    /// <summary>The policy for account identity and attribution.</summary>
    internal const string Instructions = """
        Use only the signed-in user's account and established Git author and committer identity for commits, pushes, pull requests, reviews and other authored actions.
        Never impersonate another identity or use a provider or bot identity.
        Do not add AI or provider credits, Co-Authored-By trailers, generated-by footers, provider signatures or session attribution links to commits, pull requests or other authored content.
        Preserve existing copyright and license notices. Apply these instructions to every helper and delegated task.
        If the signed-in user's identity cannot be established, stop the authored action and report the problem.
        """;

    /// <summary>Adds the identity policy to the caller's instructions.</summary>
    /// <param name="instructions">The caller's instructions.</param>
    /// <returns>The complete instructions.</returns>
    internal static string Combine(string instructions) => instructions.Length > 0 ? $"{instructions}\n\n{Instructions}" : Instructions;
}
