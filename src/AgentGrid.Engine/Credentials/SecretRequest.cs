// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Credentials;

/// <summary>Parses explicit environment requests without substituting values into a prompt.</summary>
internal static class SecretRequest
{
    /// <summary>The opening marker.</summary>
    private const string Marker = "{{secret:";

    /// <summary>The names reserved for node-managed credentials.</summary>
    private const string Prefix = "AGENTGRID_SECRET_";

    /// <summary>Maximum environment name size.</summary>
    private const int MaximumLength = 128;

    /// <summary>Maximum distinct names per turn.</summary>
    private const int MaximumCount = 8;

    /// <summary>Allowed characters in the suffix.</summary>
    private static readonly SearchValues<char> _allowed = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

    /// <summary>Reads the requested environment names in order.</summary>
    /// <param name="prompt">The user or worker request.</param>
    /// <returns>Distinct names, never values.</returns>
    /// <exception cref="InvalidOperationException">The reference is malformed or oversized.</exception>
    internal static string[] Read(string prompt)
    {
        var start = prompt.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return [];
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        do
        {
            start += Marker.Length;
            var end = prompt.IndexOf("}}", start, StringComparison.Ordinal);
            if (end < 0 || end - start > MaximumLength || !Valid(prompt[start..end]))
            {
                throw new InvalidOperationException("Use a project secret reference such as {{secret:AGENTGRID_SECRET_DOCS}}.");
            }

            _ = names.Add(prompt[start..end]);
            if (names.Count > MaximumCount)
            {
                throw new InvalidOperationException("Request at most eight project secrets per run.");
            }

            start = prompt.IndexOf(Marker, end, StringComparison.Ordinal);
        }
        while (start >= 0);

        return [.. names];
    }

    /// <summary>Checks a reserved name before it appears in approvals or audits.</summary>
    /// <param name="name">A bounded candidate.</param>
    /// <returns>Whether the name can be displayed safely.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Valid(string name) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) && name.Length > Prefix.Length && name.AsSpan(Prefix.Length).IndexOfAnyExcept(_allowed) < 0;
}
