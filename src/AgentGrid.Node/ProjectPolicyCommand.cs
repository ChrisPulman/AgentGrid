// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Node;

/// <summary>Lets the local owner edit and preview required project policies.</summary>
internal static class ProjectPolicyCommand
{
    /// <summary>The exit code for invalid command syntax.</summary>
    private const int UsageError = 2;

    /// <summary>Imports an owner policy or previews effective decisions and controls.</summary>
    /// <param name="args">The complete command.</param>
    /// <param name="output">Receives the preview.</param>
    /// <param name="policies">An isolated store, or the local owner's store.</param>
    /// <returns>Zero for a known command.</returns>
    internal static Task<int> RunAsync(string[] args, TextWriter output, ProjectPolicies? policies = null)
    {
        var store = policies ?? ProjectPolicies.Owner;
        return args switch
        {
            ["policy", "set", var file] => SetAsync(store, file, output),
            ["policy", "preview", var id, var kind, var target] => PreviewAsync(store, id, kind, target, output),
            _ => UsageAsync(output),
        };
    }

    /// <summary>Imports a validated policy into owner state.</summary>
    /// <param name="store">The owner store.</param>
    /// <param name="file">The import file.</param>
    /// <param name="output">Receives confirmation.</param>
    /// <returns>Zero after the import.</returns>
    /// <exception cref="InvalidDataException">The import document is empty.</exception>
    private static async Task<int> SetAsync(ProjectPolicies store, string file, TextWriter output)
    {
        ProjectPolicy policy;
        try
        {
            policy = JsonSerializer.Deserialize(await File.ReadAllTextAsync(file).ConfigureAwait(false), ProjectPolicyJson.Default.ProjectPolicy)
                ?? throw new InvalidDataException("The policy is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The policy contains invalid JSON or unknown fields.", exception);
        }

        store.Set(policy);
        await output.WriteLineAsync("Owner policy saved. Preview effective decisions and controls before starting work.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Shows matching policy and individual enforcement controls.</summary>
    /// <param name="store">The owner store.</param>
    /// <param name="id">The project identity.</param>
    /// <param name="kind">The resource kind.</param>
    /// <param name="target">The literal target.</param>
    /// <param name="output">Receives the preview.</param>
    /// <returns>Zero when the policy exists.</returns>
    /// <exception cref="InvalidOperationException">No owner policy exists.</exception>
    private static async Task<int> PreviewAsync(ProjectPolicies store, string id, string kind, string target, TextWriter output)
    {
        if (!Guid.TryParse(id, out var projectId) || kind is not (ProjectPolicyRule.Tool or "path" or "network"))
        {
            return await UsageAsync(output).ConfigureAwait(false);
        }

        ProjectPolicy? policy = null;
        foreach (var candidate in store.Read())
        {
            if (candidate.ProjectId == projectId)
            {
                policy = candidate;
            }
        }

        if (policy is null)
        {
            throw new InvalidOperationException("No owner policy exists for this project.");
        }

        var support = ProjectPolicies.SupportsClaude(policy) ? "supported" : "unsupported";
        await output.WriteLineAsync($"Effective decision {policy.Evaluate(kind, target)}. Precedence deny, ask, allow, default.").ConfigureAwait(false);
        await output.WriteLineAsync($"Local Claude exact tool deny control {support}.").ConfigureAwait(false);
        await output.WriteLineAsync("Other agent controls and Windows, Linux and macOS OS controls unsupported.").ConfigureAwait(false);
        await output.WriteLineAsync("Transfers to delegated and cloud hosts are blocked for required restrictions.").ConfigureAwait(false);
        await output.WriteLineAsync("Plugin directories and hooks do not gain OS isolation. Denying a named tool does not deny equivalent plugin actions.").ConfigureAwait(false);
        foreach (var rule in policy.Rules)
        {
            await output.WriteLineAsync($"{rule.Kind} {rule.Target} {rule.Decision} uses {Control(rule)}. OS control unsupported.").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Describes one rule's actual enforcement mechanism.</summary>
    /// <param name="rule">The validated rule.</param>
    /// <returns>The mechanism or unsupported status.</returns>
    private static string Control(ProjectPolicyRule rule)
    {
        if (rule.Decision == ProjectPolicyRule.Allow)
        {
            return "existing access level and host consent";
        }

        var single = new ProjectPolicy { Rules = [rule] };
        return ProjectPolicies.SupportsClaude(single) ? "local Claude --disallowedTools" : "unsupported agent control";
    }

    /// <summary>Shows the command's syntax.</summary>
    /// <param name="output">Receives the syntax.</param>
    /// <returns>The usage error code.</returns>
    private static async Task<int> UsageAsync(TextWriter output)
    {
        await output.WriteLineAsync("policy set <json-file> | policy preview <project-id> <tool|path|network> <literal-target>").ConfigureAwait(false);
        return UsageError;
    }
}
