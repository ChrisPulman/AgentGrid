// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AgentGrid.Tests;

/// <summary>Verifies sent requests render Markdown while preserving their original source.</summary>
[NotInParallel]
internal sealed class SentPromptMarkdownTests
{
    /// <summary>Initial and in-flight user requests share the formatted transcript path.</summary>
    /// <param name="kind">The request kind.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ItemKind.Prompt)]
    [Arguments(ItemKind.Message)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RequestsRenderAndRetainSource(ItemKind kind) => HeadlessApp.RunAsync(async () =>
    {
        const string source = "# Task\n\n**Review** this\n\n- First\n- Second\n\n> Details\n\n| A | B |\n|---|---|\n| 1 | 2 |";
        var item = new TranscriptItem(kind, source);
        var view = new MathView { Text = item.Text, IsFormatted = item.IsFormatted };
        var markdown = (MarkdownView)view.Children[0];
        await Assert.That(markdown.Children[0].Classes.Contains("heading")).IsTrue();
        var bold = (Run)((RichText)markdown.Children[1]).Inlines![0];
        await Assert.That(bold.FontWeight).IsEqualTo(FontWeight.SemiBold);
        await Assert.That(markdown.Children[2] is Grid).IsTrue();
        await Assert.That(markdown.Children[4] is Border).IsTrue();
        await Assert.That(markdown.Children[5] is ScrollViewer).IsTrue();
        await Assert.That(item.Text).IsEqualTo(source);
        view.Text = "**Follow-up**";
        await Assert.That(view.Text).IsEqualTo("**Follow-up**");
    });

    /// <summary>Code fences protect literal code from Markdown and mathematical interpretation.</summary>
    /// <param name="source">The fenced source.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("```csharp\n**literal** $x$\n```\nAfter")]
    [Arguments("~~~~text\n**literal** $x$\n~~~~\nAfter")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FencedCodeStaysLiteral(string source) => HeadlessApp.RunAsync(async () =>
    {
        var view = new MathView { Text = source };
        var markdown = (MarkdownView)view.Children[0];
        await Assert.That(((RichText)markdown.Children[0]).Text).IsEqualTo("**literal** $x$");
        await Assert.That(((RichText)markdown.Children[1]).Text).IsEqualTo("After");
    });

    /// <summary>Follow-ups and restored history retain Markdown and exact raw request text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HistoryPreservesFormattedRequests()
    {
        const string first = "# First\n\n**Original**";
        const string next = "## Follow-up\n\n- Keep `source`";
        var host = Guid.NewGuid();
        var run = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, first);
        var thread = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        thread.Begin(run with { RunId = Guid.NewGuid(), Prompt = next }, host);
        var restored = ThreadViewModel.Restore(thread.Capture(), static (_, _) => { }, new NoQueues())!;
        var requests = new List<string>();
        foreach (var item in restored.Main.Items)
        {
            if (!item.IsRequest)
            {
                continue;
            }

            await Assert.That(item.IsFormatted).IsTrue();
            requests.Add(item.Text);
        }

        await Assert.That(requests).IsEquivalentTo([first, next]);
    }

    /// <summary>Only web URLs become links when user Markdown is rendered.</summary>
    /// <param name="address">The link destination.</param>
    /// <param name="expected">The allowed destination, if any.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://example.com/task", "https://example.com/task")]
    [Arguments("http://example.com/task", "http://example.com/task")]
    [Arguments("javascript:alert(1)", "")]
    [Arguments("file:///C:/Windows/test.exe", "")]
    [Arguments("agentgrid://prompt?text=run", "")]
    internal async Task LinksAreRestricted(string address, string expected) =>
        await Assert.That(MarkdownInlines.Read($"[task]({address})")[0].Link).IsEqualTo(expected);

    /// <summary>Fences require matching delimiters and preserve unfinished code without treating inline code as a block.</summary>
    /// <param name="source">The Markdown source.</param>
    /// <param name="kind">The expected first block kind.</param>
    /// <param name="text">The expected literal block source.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("````text\n```\n**literal**\n````", MarkdownKind.Code, "```\n**literal**")]
    [Arguments("```text\n~~~\n**literal**", MarkdownKind.Code, "~~~\n**literal**")]
    [Arguments("```inline```", MarkdownKind.Text, "```inline```")]
    [Arguments("~~~text\n# unfinished", MarkdownKind.Code, "# unfinished")]
    internal async Task FencesHandlePromptEdgeCases(string source, MarkdownKind kind, string text)
    {
        var block = MarkdownReader.Read(source)[0];
        await Assert.That(block.Kind).IsEqualTo(kind);
        await Assert.That(block.Text).IsEqualTo(text);
    }
}
