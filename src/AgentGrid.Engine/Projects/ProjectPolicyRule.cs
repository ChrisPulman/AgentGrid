// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>A literal resource rule. A star matches all resources of its kind.</summary>
/// <param name="Kind">The resource kind.</param>
/// <param name="Target">The literal resource.</param>
/// <param name="Decision">The required decision.</param>
internal sealed record ProjectPolicyRule(string Kind, string Target, string Decision)
{
    /// <summary>The decision that permits existing access.</summary>
    internal const string Allow = "allow";

    /// <summary>The decision that requires approval.</summary>
    internal const string Ask = "ask";

    /// <summary>The decision that blocks access.</summary>
    internal const string Deny = "deny";

    /// <summary>The resource kind for provider tools.</summary>
    internal const string Tool = "tool";
}
