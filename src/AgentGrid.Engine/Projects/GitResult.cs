// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>Describes how a Git command ended.</summary>
/// <param name="Code">The exit code, which is zero on success.</param>
/// <param name="Output">What it wrote.</param>
/// <param name="Problem">What it complained about.</param>
internal sealed record GitResult(int Code, string Output, string Problem)
{
    /// <summary>Gets a value indicating whether the command succeeded.</summary>
    public bool IsSuccess => Code == 0;

    /// <summary>Requires that the command succeeded.</summary>
    /// <returns>What it wrote.</returns>
    /// <exception cref="InvalidOperationException">The command failed.</exception>
    internal string Require() => IsSuccess ? Output : throw new InvalidOperationException(Problem.Length > 0 ? Problem : Output);
}
