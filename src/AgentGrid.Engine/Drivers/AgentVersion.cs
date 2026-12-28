// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds an agent's version.</summary>
internal static class AgentVersion
{
    /// <summary>Asks an agent for its version.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The version, or an empty string when the agent gives none.</returns>
    internal static async Task<string> ReadAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(agent.Path, ["--version"]) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var (name, value) in agent.Environment)
        {
            info.Environment[name] = value;
        }

        GitInteraction.Configure(info, catalogCheck: true);
        var result = await ToolProcess.RunAsync(info, cancellationToken).ConfigureAwait(false);
        return Parse(result.Output);
    }

    /// <summary>Finds the version number in a line such as <c>codex-cli 0.180.0</c> or <c>v1.0.2</c>.</summary>
    /// <param name="text">The line.</param>
    /// <returns>The version, or an empty string when there is none.</returns>
    internal static string Parse(ReadOnlySpan<char> text)
    {
        foreach (var range in text.SplitAny(' ', '\n', '\r', '(', ')'))
        {
            // Some makers write the letter v before the number.
            var word = text[range].TrimStart('v');
            if (!word.IsEmpty && char.IsAsciiDigit(word[0]) && word.Contains('.'))
            {
                return word.TrimEnd('.').ToString();
            }
        }

        return string.Empty;
    }
}
