// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Stores restrictions selected locally by the owner, outside project content.</summary>
/// <param name="folder">The owner state folder.</param>
internal sealed class ProjectPolicies(string folder)
{
    /// <summary>Gets the store used by the local owner.</summary>
    internal static ProjectPolicies Owner => new(AgentGridPaths.Node);

    /// <summary>Gets the managed settings from the same node profile.</summary>
    internal Managed.ManagedPolicy Management => new(folder);

    /// <summary>Reports which restrictions Claude process flags can enforce.</summary>
    /// <param name="policy">The validated policy.</param>
    /// <returns>Whether all required restrictions are supported.</returns>
    internal static bool SupportsClaude(ProjectPolicy policy)
    {
        if (policy.Default != ProjectPolicyRule.Allow)
        {
            return false;
        }

        foreach (var rule in policy.Rules)
        {
            if (rule.Decision != ProjectPolicyRule.Allow && !IsClaudeDeny(rule))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates the explicit policy language.</summary>
    /// <param name="policy">The imported policy.</param>
    /// <exception cref="InvalidDataException">The policy is incomplete or invalid.</exception>
    internal static void Validate(ProjectPolicy policy)
    {
        if (policy is null || policy.ProjectId == Guid.Empty || string.IsNullOrWhiteSpace(policy.Folder))
        {
            throw new InvalidDataException("A policy needs a project identifier and absolute folder.");
        }

        if (!Path.IsPathFullyQualified(policy.Folder) || !IsDecision(policy.Default) || policy.Rules is null)
        {
            throw new InvalidDataException("A policy needs an absolute folder, default allow, ask or deny, and rules.");
        }

        foreach (var rule in policy.Rules)
        {
            ValidateRule(rule);
        }
    }

    /// <summary>Reads the owner policy or fails closed for invalid content.</summary>
    /// <returns>The validated owner policies.</returns>
    /// <exception cref="InvalidDataException">The policy document is empty.</exception>
    internal ProjectPolicy[] Read()
    {
        var path = Path.Combine(folder, "project-policies.json");
        if (!File.Exists(path))
        {
            return [];
        }

        ProjectPolicy[] policies;
        try
        {
            policies = JsonSerializer.Deserialize(File.ReadAllText(path), ProjectPolicyJson.Default.ProjectPolicyArray)
                ?? throw new InvalidDataException("The owner policy is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The owner policy contains invalid JSON or unknown fields.", exception);
        }

        foreach (var policy in policies)
        {
            Validate(policy);
        }

        return policies;
    }

    /// <summary>Replaces a project's policy after validating all rules.</summary>
    /// <param name="policy">The owner's selection.</param>
    internal void Set(ProjectPolicy policy)
    {
        Validate(policy);
        _ = Directory.CreateDirectory(folder);
        using var editing = new FileStream(Path.Combine(folder, "project-policies.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        List<ProjectPolicy> policies = [];
        foreach (var existing in Read())
        {
            if (existing.ProjectId != policy.ProjectId)
            {
                policies.Add(existing);
            }
        }

        policies.Add(policy);
        var path = Path.Combine(folder, "project-policies.json");
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(policies.ToArray(), ProjectPolicyJson.Default.ProjectPolicyArray));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Rejects execution without a control for every required restriction.</summary>
    /// <param name="projectId">The stable project identity.</param>
    /// <param name="projectFolder">The original folder or copy.</param>
    /// <param name="kind">The execution provider.</param>
    /// <param name="isCloud">Whether execution is external.</param>
    /// <exception cref="InvalidOperationException">A required control is unavailable.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RequireSupported(Guid projectId, string projectFolder, AgentKind kind = AgentKind.None, bool isCloud = false) =>
        Check(Read(), projectId, projectFolder, kind, isCloud);

    /// <summary>Checks a run before workspace creation or invoking a driver.</summary>
    /// <param name="request">The run.</param>
    /// <param name="kind">The execution provider.</param>
    /// <param name="isCloud">Whether execution is external.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RequireSupported(RunRequest request, AgentKind kind = AgentKind.None, bool isCloud = false) =>
        RequireSupported(request.ProjectId, request.WorkingDirectory, kind, isCloud);

    /// <summary>Gets exact denied tool names supported by the local Claude integration.</summary>
    /// <param name="request">The run.</param>
    /// <returns>Names supplied to the provider's deny option.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string[] ClaudeDeniedTools(RunRequest request) => Authorize(request, AgentKind.Claude);

    /// <summary>Checks and snapshots controls from one owner policy read.</summary>
    /// <param name="request">The run.</param>
    /// <param name="kind">The provider.</param>
    /// <param name="isCloud">Whether execution is external.</param>
    /// <returns>The exact local tool denials for this admission.</returns>
    internal string[] Authorize(RunRequest request, AgentKind kind, bool isCloud = false)
    {
        var snapshot = Read();
        Check(snapshot, request.ProjectId, request.WorkingDirectory, kind, isCloud);
        HashSet<string> denied = [with(StringComparer.Ordinal)];
        foreach (var policy in snapshot)
        {
            if (!Applies(policy, request.ProjectId, request.WorkingDirectory))
            {
                continue;
            }

            foreach (var rule in policy.Rules)
            {
                if (rule.Kind == ProjectPolicyRule.Tool && rule.Decision == ProjectPolicyRule.Deny)
                {
                    _ = denied.Add(rule.Target);
                }
            }
        }

        return [.. denied];
    }

    /// <summary>Verifies every restriction in a consistent owner snapshot.</summary>
    /// <param name="snapshot">The validated snapshot.</param>
    /// <param name="projectId">The project identity.</param>
    /// <param name="projectFolder">The working directory.</param>
    /// <param name="kind">The provider.</param>
    /// <param name="isCloud">Whether execution is external.</param>
    /// <exception cref="InvalidOperationException">A required control is unsupported.</exception>
    private static void Check(ProjectPolicy[] snapshot, Guid projectId, string projectFolder, AgentKind kind, bool isCloud)
    {
        foreach (var policy in snapshot)
        {
            if (Applies(policy, projectId, projectFolder) && policy.IsRestricted && !CanEnforce(policy, projectFolder, kind, isCloud))
            {
                throw new InvalidOperationException("The owner requires unsupported project restrictions. Execution is blocked. "
                    + "Review project policy and enforcement support on the owning host.");
            }
        }
    }

    /// <summary>Recognizes provider deny names without permission expressions or switches.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>Whether it is an exact Claude tool denial.</returns>
    private static bool IsClaudeDeny(ProjectPolicyRule rule)
    {
        if (rule.Kind != ProjectPolicyRule.Tool || rule.Decision != ProjectPolicyRule.Deny || rule.Target.Length == 0)
        {
            return false;
        }

        return rule.Target is "Bash" or "Read" or "Edit" or "Write" or "WebFetch" or "WebSearch";
    }

    /// <summary>Matches stable identity or conservatively handles an unidentified run.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="projectId">The run's identity.</param>
    /// <param name="projectFolder">The requested folder.</param>
    /// <returns>Whether the policy applies.</returns>
    private static bool Applies(ProjectPolicy policy, Guid projectId, string projectFolder)
    {
        if (projectId == Guid.Empty || policy.ProjectId == projectId)
        {
            return true;
        }

        if (IsAmbiguous(projectFolder) || IsAmbiguous(policy.Folder))
        {
            return true;
        }

        var requested = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectFolder));
        var protectedFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(policy.Folder));
        return ContainsFolder(protectedFolder, requested) || ContainsFolder(requested, protectedFolder);
    }

    /// <summary>Checks all prerequisites for the supported local provider route.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="projectFolder">The requested folder.</param>
    /// <param name="kind">The provider.</param>
    /// <param name="isCloud">Whether the provider is external.</param>
    /// <returns>Whether every prerequisite holds.</returns>
    private static bool CanEnforce(ProjectPolicy policy, string projectFolder, AgentKind kind, bool isCloud)
    {
        if (isCloud || kind != AgentKind.Claude || IsAmbiguous(projectFolder) || IsAmbiguous(policy.Folder))
        {
            return false;
        }

        return SupportsClaude(policy);
    }

    /// <summary>Matches complete normalized directory boundaries conservatively across platforms.</summary>
    /// <param name="parent">The parent folder.</param>
    /// <param name="child">The possible child folder.</param>
    /// <returns>Whether the folders overlap.</returns>
    private static bool ContainsFolder(string parent, string child)
    {
        var prefix = Path.EndsInDirectorySeparator(parent) ? parent : $"{parent}{Path.DirectorySeparatorChar}";
        return string.Equals(parent, child, StringComparison.OrdinalIgnoreCase) || child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rejects missing, relative, inaccessible and linked directories.</summary>
    /// <param name="path">The requested directory.</param>
    /// <returns>Whether the boundary cannot be verified.</returns>
    private static bool IsAmbiguous(string path)
    {
        if (!Path.IsPathFullyQualified(path) || HasDotSegments(path))
        {
            return true;
        }

        try
        {
            for (var current = new DirectoryInfo(Path.GetFullPath(path)); current is not null; current = current.Parent)
            {
                if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>Rejects lexical parent traversal before normalization can hide a linked component.</summary>
    /// <param name="path">The directory spelling.</param>
    /// <returns>Whether it contains a dot segment.</returns>
    private static bool HasDotSegments(string path)
    {
        var text = path.AsSpan();
        foreach (var segment in text.SplitAny("/\\"))
        {
            var part = text[segment];
            if (part.SequenceEqual(".".AsSpan()) || part.SequenceEqual("..".AsSpan()))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Validates one resource rule.</summary>
    /// <param name="rule">The imported rule.</param>
    /// <exception cref="InvalidDataException">The rule is not a supported expression.</exception>
    private static void ValidateRule(ProjectPolicyRule rule)
    {
        if (rule is null || rule.Kind is not (ProjectPolicyRule.Tool or "path" or "network") || !IsDecision(rule.Decision) || string.IsNullOrWhiteSpace(rule.Target))
        {
            throw new InvalidDataException("A rule needs tool, path or network, a target, and allow, ask or deny.");
        }

        if (rule.Kind == "path" && rule.Target != "*" && !Path.IsPathFullyQualified(rule.Target))
        {
            throw new InvalidDataException("Path rules require an absolute path or *.");
        }
    }

    /// <summary>Recognizes decisions.</summary>
    /// <param name="decision">The text.</param>
    /// <returns>Whether it is a decision.</returns>
    private static bool IsDecision(string decision) => decision is ProjectPolicyRule.Allow or ProjectPolicyRule.Ask or ProjectPolicyRule.Deny;
}
