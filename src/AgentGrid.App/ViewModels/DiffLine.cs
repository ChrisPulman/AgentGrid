// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a line of a comparison.</summary>
/// <param name="Text">The line.</param>
internal sealed record DiffLine(string Text)
{
    /// <summary>Gets the one based row in the displayed comparison.</summary>
    public int Row { get; init; }

    /// <summary>Gets a value indicating whether the line is new.</summary>
    public bool IsAdded => Text.StartsWith('+') && !IsHeader;

    /// <summary>Gets a value indicating whether the line is gone.</summary>
    public bool IsRemoved => Text.StartsWith('-') && !IsHeader;

    /// <summary>Gets a value indicating whether the line starts a part of the comparison.</summary>
    public bool IsHeader => Text.StartsWith("@@", StringComparison.Ordinal) || Text.StartsWith("+++ ", StringComparison.Ordinal) || Text.StartsWith("--- ", StringComparison.Ordinal);

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Row} {Text}";

    /// <summary>Splits a comparison into lines.</summary>
    /// <param name="text">The comparison.</param>
    /// <returns>The lines without the ones that only matter to programs.</returns>
    internal static DiffLine[] Split(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var lines = new List<DiffLine>();
        foreach (var range in text.AsSpan().Split('\n'))
        {
            var line = text.AsSpan(range).TrimEnd('\r');
            if (!line.StartsWith("diff --git") && !line.StartsWith("index ") && !line.StartsWith("new file") && !line.StartsWith("deleted file"))
            {
                lines.Add(new(line.ToString()) { Row = lines.Count + 1 });
            }
        }

        return [.. lines];
    }
}
