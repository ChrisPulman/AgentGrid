// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Tests how streamed text becomes paragraphs, headings and code.</summary>
internal sealed class TranscriptTests
{
    /// <summary>The text looks the same no matter how it is cut into pieces.</summary>
    /// <param name="size">The size of a piece.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(1)]
    [Arguments(7)]
    [Arguments(1000)]
    internal async Task TextIsSplitTheSameWay(int size)
    {
        const string Text = "# Title\nFirst line\nsecond line\n\n```cs\nvar x = 1;\n\nvar y = 2;\n```\nAfter\n```agentgrid\n{}\n```";
        var transcript = new Transcript();
        for (var index = 0; index < Text.Length; index += size)
        {
            transcript.Append(ItemKind.Answer, new(Text.Substring(index, Math.Min(size, Text.Length - index))));
        }

        transcript.Complete();
        transcript.Append(ItemKind.Answer, new("`Next` turn"));
        transcript.Complete();
        var shown = new StringBuilder();
        foreach (var item in transcript.Items)
        {
            _ = shown.Append(item.Kind).Append('=').Append(item.Text).Append('|');
        }

        await Assert.That(shown.ToString()).IsEqualTo("Heading=Title|Answer=First line\nsecond line|Code=var x = 1;\n\nvar y = 2;|Answer=After|Answer=`Next` turn|");
    }
}
