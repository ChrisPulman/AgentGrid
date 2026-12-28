// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Exercises completed, bounded, inert transcript replies.</summary>
internal sealed class ReplyTranscriptTests
{
    /// <summary>The trusted transport server name used by native replies.</summary>
    private const string TrustedServer = "trusted";

    /// <summary>An ASCII body above the document byte limit.</summary>
    private const int OversizedAsciiLength = 70_000;

    /// <summary>A multibyte body above the document byte limit.</summary>
    private const int OversizedUnicodeLength = 22_000;

    /// <summary>The largest retained source fragment.</summary>
    private const int MaximumRetainedLength = 65_537;

    /// <summary>The small stream fragment used by rejection cases.</summary>
    private const int FragmentLength = 7;

    /// <summary>Captures a completed document consistently across stream boundaries.</summary>
    /// <param name="size">The fragment length.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(1)]
    [Arguments(7)]
    [Arguments(1000)]
    internal async Task HtmlIsCompletedWithReadableFallback(int size)
    {
        const int expectedItems = 3;
        const string Html = "<html><head><style>bad</style></head><body><h1>Hello &amp; world</h1><script>evil()</script><p>Answer</p></body></html>";
        var transcript = Stream($"Before\n\n```html\n{Html}\n```\nAfter", size);
        await Assert.That(transcript.Items.Count).IsEqualTo(expectedItems);
        var reply = transcript.Items[1];
        await Assert.That(reply.Reply!.Html).IsEqualTo(Html);
        await Assert.That(reply.Text).IsEqualTo("Hello & world Answer");
        await Assert.That(reply.Reply.Server).IsEqualTo(string.Empty);
        await Assert.That(transcript.Items[^1].Text).IsEqualTo("After");
    }

    /// <summary>Accepts both MCP resource array names and ignores untrusted server metadata.</summary>
    /// <param name="property">The resource array name.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("content")]
    [Arguments("contents")]
    internal async Task McpResourceIsCaptured(string property)
    {
        var resource = $$$"""{"server":"untrusted","{{{property}}}":[{"type":"resource","resource":{"mimeType":"text/html;profile=mcp-app","text":"<p>Resource</p>"}}]}""";
        var transcript = Stream($"```mcp-app\n{resource}\n```", 1);
        await Assert.That(transcript.Items.Count).IsEqualTo(1);
        var reply = transcript.Items[0].Reply!;
        await Assert.That(reply.Html).IsEqualTo("<p>Resource</p>");
        await Assert.That(reply.Fallback).IsEqualTo("Resource");
        await Assert.That(reply.Result).IsEqualTo(resource);
        await Assert.That(reply.Server).IsEqualTo(string.Empty);
    }

    /// <summary>Rejects incomplete, malformed and oversized reply captures.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidRepliesRemainInert()
    {
        var oversizedAscii = new string('x', OversizedAsciiLength);
        var oversizedUnicode = new string('界', OversizedUnicodeLength);
        foreach (var input in new[] { "```html\n<p>unfinished</p>", "```mcp-app\n{bad}\n```", $"```html\n{oversizedAscii}\n```", $"```html\n<p>{oversizedUnicode}</p>\n```" })
        {
            var transcript = Stream(input, FragmentLength);
            foreach (var item in transcript.Items)
            {
                await Assert.That(item.Reply).IsNull();
                await Assert.That(item.Text.Length <= MaximumRetainedLength).IsTrue();
            }
        }
    }

    /// <summary>Prompts and reasoning never become interactive replies.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlyAnswerFencesCreateReplies()
    {
        var transcript = new Transcript();
        transcript.Add(ItemKind.Prompt, "```html\n<p>prompt</p>\n```");
        transcript.Append(ItemKind.Reasoning, new("```html\n<p>reasoning</p>\n```"));
        transcript.Complete();
        foreach (var item in transcript.Items)
        {
            await Assert.That(item.Reply).IsNull();
        }

        var raw = Stream("```mcp-app\n<p>Raw HTML</p>\n```", 1);
        await Assert.That(raw.Items.Count).IsEqualTo(1);
        await Assert.That(raw.Items[0].Reply!.Fallback).IsEqualTo("Raw HTML");
    }

    /// <summary>Publishing a reply raises its observable property notification.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplyChangesNotifyBindings()
    {
        var item = new TranscriptItem(ItemKind.Answer, "text");
        var changed = string.Empty;
        item.PropertyChanged += (_, args) => changed = args.PropertyName ?? string.Empty;
        item.Reply = new("<p>text</p>", "text", string.Empty, string.Empty);
        await Assert.That(changed).IsEqualTo(nameof(TranscriptItem.Reply));
    }

    /// <summary>Native tool replies retain their trusted server and separate readable text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ActivityReplyIsValidated()
    {
        var transcript = new Transcript();
        transcript.Add(new("tool", "result") { Reply = new("<p>tool</p>", "Accessible tool result", "{\"ok\":true}", TrustedServer) });
        await Assert.That(transcript.Items.Count).IsEqualTo(1);
        var item = transcript.Items[0];
        await Assert.That(item.Text).IsEqualTo("Accessible tool result");
        await Assert.That(item.Reply!.Server).IsEqualTo(TrustedServer);
        await Assert.That(item.Reply.Result).IsEqualTo("{\"ok\":true}");
        transcript.Add(new("tool", "invalid") { Reply = new("<p>bad</p>", "bad", "[]", TrustedServer) });
        await Assert.That(transcript.Items[^1].Reply).IsNull();
        transcript.Add(new("tool", "oversized") { Reply = new(new string('界', OversizedUnicodeLength), "bad", string.Empty, TrustedServer) });
        await Assert.That(transcript.Items[^1].Reply).IsNull();
    }

    /// <summary>Streams and completes text using arbitrary fragments.</summary>
    /// <param name="text">The input.</param>
    /// <param name="size">The fragment length.</param>
    /// <returns>The completed transcript.</returns>
    private static Transcript Stream(string text, int size)
    {
        var transcript = new Transcript();
        for (var index = 0; index < text.Length; index += size)
        {
            transcript.Append(ItemKind.Answer, new(text.Substring(index, Math.Min(size, text.Length - index))));
        }

        transcript.Complete();
        return transcript;
    }
}
