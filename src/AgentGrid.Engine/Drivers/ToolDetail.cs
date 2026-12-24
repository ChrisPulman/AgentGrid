// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace AgentGrid.Engine.Drivers;

/// <summary>Chooses the part of a tool's input that tells a person most.</summary>
internal static class ToolDetail
{
    /// <summary>The most bytes of raw input to show.</summary>
    private const int MaxLength = 2000;

    /// <summary>Describes a tool's input.</summary>
    /// <param name="input">A cursor on the input.</param>
    /// <param name="line">The whole line.</param>
    /// <returns>The description.</returns>
    internal static string Describe(JsonCursor input, ReadOnlySpan<byte> line)
    {
        if (!input.Exists)
        {
            return string.Empty;
        }

        string[] candidates =
        [
            input["command"u8].GetString(),
            input["file_path"u8].GetString(),
            input["pattern"u8].GetString(),
            input["url"u8].GetString(),
            input["query"u8].GetString(),
            input["description"u8].GetString(),
        ];
        foreach (var candidate in candidates)
        {
            if (candidate.Length > 0)
            {
                return candidate;
            }
        }

        var raw = input.CopyRaw(line);
        return Encoding.UTF8.GetString(raw.AsSpan(0, Math.Min(raw.Length, MaxLength)));
    }
}
