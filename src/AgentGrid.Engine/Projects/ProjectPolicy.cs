// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Engine.Projects;

/// <summary>An owner's required restrictions for a stable project identifier.</summary>
internal sealed record ProjectPolicy
{
    /// <summary>Gets the project identifier.</summary>
    public Guid ProjectId { get; init; }

    /// <summary>Gets the original absolute folder.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Gets the decision when no rule matches.</summary>
    public string Default { get; init; } = ProjectPolicyRule.Allow;

    /// <summary>Gets the required rules.</summary>
    public ProjectPolicyRule[] Rules { get; init; } = [];

    /// <summary>Gets whether execution requires a verified control.</summary>
    [JsonIgnore]
    public bool IsRestricted => Default != ProjectPolicyRule.Allow || Array.Exists(Rules, static rule => rule.Decision != ProjectPolicyRule.Allow);

    /// <summary>Previews deny before ask before allow, then the default.</summary>
    /// <param name="kind">The resource kind.</param>
    /// <param name="target">The literal target.</param>
    /// <returns>The effective decision.</returns>
    internal string Evaluate(string kind, string target)
    {
        ProjectPolicies.Validate(this);
        var decision = string.Empty;
        foreach (var rule in Rules)
        {
            if (!Matches(rule, kind, target))
            {
                continue;
            }

            if (rule.Decision == ProjectPolicyRule.Deny)
            {
                return ProjectPolicyRule.Deny;
            }

            if (rule.Decision == ProjectPolicyRule.Ask || decision.Length == 0)
            {
                decision = rule.Decision;
            }
        }

        return decision.Length == 0 ? Default : decision;
    }

    /// <summary>Matches literal resources or a universal star.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="kind">The resource kind.</param>
    /// <param name="target">The target.</param>
    /// <returns>Whether the rule matches.</returns>
    private static bool Matches(ProjectPolicyRule rule, string kind, string target) => rule.Kind == kind
        && (rule.Target == "*" || string.Equals(rule.Target, target, kind == ProjectPolicyRule.Tool ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
}
