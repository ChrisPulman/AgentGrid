// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Runs;

/// <summary>Checks a master's request against the owner's rules.</summary>
internal static class RunValidator
{
    /// <summary>Finds a reason to refuse a run.</summary>
    /// <param name="request">The request.</param>
    /// <param name="limits">The limits in force.</param>
    /// <returns>The reason, or an empty string when the run may start.</returns>
    internal static string FindProblem(RunRequest request, NodeLimits limits)
    {
        if (request.Permission > limits.MaxPermission)
        {
            return $"This node allows at most {limits.MaxPermission} access. Its owner can change that on the node.";
        }

        if (!ArgumentGuard.IsSafe(request.Model) || !ArgumentGuard.IsSafe(request.Effort) || !ArgumentGuard.IsSafe(request.SessionId))
        {
            return "The model, effort or conversation contains characters that are not allowed.";
        }

        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return "The task is empty.";
        }

        if (request.ProjectId != Guid.Empty)
        {
            return Repository.IsCommit(request.Commit) ? string.Empty : "The state of the project is missing.";
        }

        return Directory.Exists(request.WorkingDirectory) ? string.Empty : $"The folder {request.WorkingDirectory} does not exist on this node.";
    }
}
