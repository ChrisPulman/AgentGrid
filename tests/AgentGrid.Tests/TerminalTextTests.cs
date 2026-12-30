// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Verifies readable plain text from terminal control sequences.</summary>
internal sealed class TerminalTextTests
{
    /// <summary>Cursor-based CLI rendering keeps words and lines readable across host reads.</summary>
    /// <returns>The transcript checks.</returns>
    [Test]
    internal async Task CursorSpacingAcrossChunks()
    {
        var text = new TerminalText();
        await Assert.That(text.Append("Trust\u001b[")).IsEqualTo("Trust");
        await Assert.That(text.Append("1Cthis\u001b[999999999Cfolder?\u001b[3;")).IsEqualTo(" this folder?");
        await Assert.That(text.Append("1H\u001b[1mYes\u001b[0m\r")).IsEqualTo("\nYes");
        await Assert.That(text.Append("\nNo\u001b]0;hidden\a\u001b[B")).IsEqualTo("\nNo");
        text.Reset();
        await Assert.That(text.Append("Next")).IsEqualTo("Next");
    }
}
