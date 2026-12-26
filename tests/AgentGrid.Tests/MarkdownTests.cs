// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Tests how the Markdown of an answer is read.</summary>
internal sealed class MarkdownTests
{
    /// <summary>Lines become paragraphs, lists, quotations and tables.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The parts.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("One\ntwo\n\nthree", "Text:One\ntwo|Text:three|")]
    [Arguments("Text\n- a\n  b\n  1. c\n- [x] d", "Text:Text|Item0•:a b|Item11.:c|Item0☑:d|")]
    [Arguments("> a\n> b\n---\n## H", "Quote:a\nb|Rule:|Heading:H|")]
    [Arguments("|A|B|\n|---|:-:|\n|1|2|\nEnd", "Table:|A|B|\n|---|:-:|\n|1|2||Text:End|")]
    [Arguments("|A|B|\n-5 or #7", "Text:|A|B|\n-5 or #7|")]
    [Arguments("", "")]
    internal async Task BlocksAreRead(string text, string expected)
    {
        var shown = new StringBuilder();
        foreach (var block in MarkdownReader.Read(text))
        {
            _ = shown.Append(block.Kind);
            _ = block.Kind == MarkdownKind.Item ? shown.Append(block.Level).Append(block.Marker) : shown;
            _ = shown.Append(':').Append(block.Text).Append('|');
        }

        await Assert.That(shown.ToString()).IsEqualTo(expected);
    }

    /// <summary>Marks inside of a line are taken away, and signs without a meaning stay.</summary>
    /// <param name="text">The line.</param>
    /// <param name="expected">The pieces.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("a **b** c", "a |b:Bold| c|")]
    [Arguments("**D2:** `x_y` *i* ~~s~~", "D2::Bold| |x_y:Code| |i:Italic| |s:Strike|")]
    [Arguments("**a *b***", "a :Bold|b:Bold, Italic|")]
    [Arguments("**`a*b`**", "a*b:Bold, Code|")]
    [Arguments("max_size_now, 2 * 3 * 4 and C:\\Temp", "max_size_now, 2 * 3 * 4 and C:\\Temp|")]
    [Arguments("**open and `open", "**open and `open|")]
    [Arguments("\\*a\\*", "*|a|*|")]
    [Arguments("[a **b**](https://x.y/(z) \"T\").", "a >https://x.y/(z)|b:Bold>https://x.y/(z)|.|")]
    [Arguments("[a](src/a.cs) [1]", "a| [1]|")]
    [Arguments("[a](file:///c:/x.exe)", "a|")]
    [Arguments("see https://x.y/z. <http://q>", "see |https://x.y/z>https://x.y/z|. |http://q>http://q|")]
    internal async Task MarksAreRead(string text, string expected)
    {
        var shown = new StringBuilder();
        foreach (var span in MarkdownInlines.Read(text))
        {
            _ = shown.Append(span.Text);
            _ = span.Style == MarkdownStyle.None ? shown : shown.Append(':').Append(span.Style);
            _ = span.Link.Length == 0 ? shown : shown.Append('>').Append(span.Link);
            _ = shown.Append('|');
        }

        await Assert.That(shown.ToString()).IsEqualTo(expected);
    }

    /// <summary>The cells of a table can have code with the sign that divides them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CellsAreRead() => await Assert.That(MarkdownReader.ReadCells("| a | `b|c` | d\\|e |")).IsEquivalentTo(["a", "`b|c`", "d|e"]);
}
