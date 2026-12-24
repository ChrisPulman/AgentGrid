// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace AgentGrid.Core.Updates;

/// <summary>Orders the versions of AgentGrid as Semantic Versioning does.</summary>
/// <param name="Major">The first number.</param>
/// <param name="Minor">The second number.</param>
/// <param name="Patch">The third number.</param>
/// <param name="Label">What marks a version before the release, such as alpha.0.12, or an empty string.</param>
internal readonly record struct ReleaseVersion(int Major, int Minor, int Patch, string Label)
{
    /// <summary>The numbers of a version.</summary>
    private const int Numbers = 3;

    /// <summary>Checks whether a version is newer than another one. A text that is not a version is never newer, and nothing is newer than it.</summary>
    /// <param name="candidate">The version that may be newer.</param>
    /// <param name="current">The other version.</param>
    /// <returns>Whether it is.</returns>
    internal static bool IsNewer(string candidate, string current) =>
        TryParse(candidate, out var next) && TryParse(current, out var known) && next.CompareTo(known) > 0;

    /// <summary>Reads a version. What follows a plus sign says how it was built and does not count.</summary>
    /// <param name="text">The text.</param>
    /// <param name="version">The version.</param>
    /// <returns>Whether the text is a version.</returns>
    internal static bool TryParse(string text, out ReleaseVersion version)
    {
        version = default;
        var rest = text.AsSpan();
        var build = rest.IndexOf('+');
        rest = build < 0 ? rest : rest[..build];
        var dash = rest.IndexOf('-');
        var label = dash < 0 ? string.Empty : rest[(dash + 1)..].ToString();
        rest = dash < 0 ? rest : rest[..dash];
        Span<int> numbers = stackalloc int[Numbers];
        var count = 0;
        foreach (var part in rest.Split('.'))
        {
            if (count == Numbers || !int.TryParse(rest[part], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[count]))
            {
                return false;
            }

            count++;
        }

        version = new(numbers[0], numbers[1], numbers[^1], label);
        return count == Numbers;
    }

    /// <summary>Compares this version with another one.</summary>
    /// <param name="other">The other version.</param>
    /// <returns>More than zero when this version is newer, and less than zero when it is older.</returns>
    internal int CompareTo(in ReleaseVersion other)
    {
        var order = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (order != 0)
        {
            return order;
        }

        // The release comes after everything that led to it.
        return Label.Length == 0 || other.Label.Length == 0
            ? other.Label.Length.CompareTo(Label.Length)
            : CompareLabels(Label, other.Label);
    }

    /// <summary>Compares two labels part by part. Numbers count as numbers, and they come before words.</summary>
    /// <param name="left">The first label.</param>
    /// <param name="right">The second label.</param>
    /// <returns>Their order.</returns>
    private static int CompareLabels(string left, string right)
    {
        var (first, second) = (left.Split('.'), right.Split('.'));
        for (var index = 0; index < Math.Min(first.Length, second.Length); index++)
        {
            var isNumber = ulong.TryParse(first[index], NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            var isOtherNumber = ulong.TryParse(second[index], NumberStyles.None, CultureInfo.InvariantCulture, out var otherNumber);
            var order = isNumber && isOtherNumber ? number.CompareTo(otherNumber) : isOtherNumber.CompareTo(isNumber);
            order = order == 0 && !isNumber ? string.CompareOrdinal(first[index], second[index]) : order;
            if (order != 0)
            {
                return order;
            }
        }

        return first.Length.CompareTo(second.Length);
    }
}
