// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Describes the selected execution environments without changing worker selection.</summary>
internal sealed partial class PromptWriter
{
    /// <summary>Writes standing instructions for the actual worker after any scheduling fallback.</summary>
    /// <param name="worker">The selected worker.</param>
    /// <returns>The worker instructions and its execution environment.</returns>
    internal string WriteWorkerInstructions(NodeProfile worker)
    {
        var text = new StringBuilder(worker.Instructions).AppendLine();
        WriteExecutionEnvironment(text, worker, "Your execution environment", includeGuidance: true);
        return text.ToString();
    }

    /// <summary>Writes the rules for delegating platform-dependent work.</summary>
    /// <param name="text">The target.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void WritePlatformGuidance(StringBuilder text) => text.AppendLine("""
        - Only the listed ready nodes may take work. Match their execution OS to the task, for example Windows for WPF or macOS for Xcode.
        - Verify SDKs, devices and other prerequisites. Report missing environments instead of claiming tests ran on an incompatible or unknown OS.
        - For cross-platform changes, distribute validation across the required operating systems when available.
        """);

    /// <summary>Writes the execution environment of the actual selected agent.</summary>
    /// <param name="text">The target.</param>
    /// <param name="node">The selected node.</param>
    /// <param name="subject">The heading.</param>
    /// <param name="includeGuidance">Whether to include instructions for this agent.</param>
    private void WriteExecutionEnvironment(StringBuilder text, NodeProfile node, string subject, bool includeGuidance)
    {
        var agent = FindAgent(node);
        var platform = agent is null ? "Unknown" : ExecutionPlatform.Resolve(hosts.PlatformFor(node), agent, node.CloudPlatform);
        _ = text.Append(subject).Append(": ").Append(platform);
        if (agent?.IsHosted == true)
        {
            _ = text.Append(" (expected hosted job OS; verify inside the job before platform-specific work; GitHub project files only, no local workspace access)");
        }
        else if (hosts.Find(node.HostId)?.Calls.IsCloudHost == true)
        {
            _ = text.Append(" (paired cloud host)");
        }

        _ = text.AppendLine(".");
        if (node.Availability is { } schedule)
        {
            _ = text.Append("  Weekly availability: ").AppendLine(schedule.Describe(hosts.UtcNow));
            if (includeGuidance)
            {
                _ = text.AppendLine("Finish and report before the window closes. If time runs short, preserve progress and report remaining work.");
            }
        }

        if (includeGuidance)
        {
            _ = text.AppendLine("Use commands and paths for your execution OS. Verify required tools and report missing prerequisites.");
        }
    }
}
