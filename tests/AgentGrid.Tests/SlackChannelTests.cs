// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks Slack sender filtering, thread references and application-level errors.</summary>
internal sealed class SlackChannelTests
{
    /// <summary>Fixture reviewed text.</summary>
    private const string ReviewedText = "Reviewed";

    /// <summary>Fixture input text.</summary>
    private const string InputText = "Input";

    /// <summary>The approved Slack channel.</summary>
    private const string Channel = "C12345";

    /// <summary>The approved human.</summary>
    private const string Sender = "U12345";

    /// <summary>The initial message timestamp.</summary>
    private const string Root = "1700000000.000001";

    /// <summary>The reply timestamp.</summary>
    private const string Reply = "1700000001.000002";

    /// <summary>Continues a long conversation after the last fetched reply.</summary>
    /// <returns>The pagination assertions.</returns>
    [Test]
    internal async Task AdvancesReplyPage()
    {
        List<string> queries = [];
        using var handler = new ChannelHandler(request =>
        {
            queries.Add(request.RequestUri!.Query);
            return request.RequestUri.AbsolutePath.EndsWith("conversations.replies", StringComparison.Ordinal)
                ? $$"""{"ok":true,"messages":[{"type":"message","user":"{{Sender}}","ts":"{{Reply}}","thread_ts":"{{Root}}","text":"More detail"}]}"""
                : $$"""{"ok":true,"messages":[{"type":"message","user":"{{Sender}}","ts":"{{Root}}","text":"Review","reply_count":1}]}""";
        });
        using var client = handler.CreateClient();
        var adapter = new SlackChannel(new(client));
        var source = Source();
        _ = await adapter.ReadAsync(source, CancellationToken.None);
        _ = await adapter.ReadAsync(source, CancellationToken.None);
        await Assert.That(queries[^1]).Contains($"oldest={Reply}");
    }

    /// <summary>Only the approved human's ordinary posts enter the same thread.</summary>
    /// <returns>The filtered event checks.</returns>
    [Test]
    internal async Task FiltersUsersAndPollsThreadReplies()
    {
        List<string> paths = [];
        using var handler = new ChannelHandler(request =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return request.RequestUri.AbsolutePath.EndsWith("conversations.replies", StringComparison.Ordinal)
                ? $$"""
                    {"ok":true,"messages":[{"type":"message","user":"{{Sender}}","ts":"{{Root}}","text":"Review this"},
                     {"type":"message","user":"{{Sender}}","ts":"{{Reply}}","thread_ts":"{{Root}}","text":"Focus on tests"}]}
                    """
                : $$"""
                    {"ok":true,"messages":[{"type":"message","user":"{{Sender}}","ts":"{{Root}}","text":"Review this","reply_count":1},
                     {"type":"message","user":"UOTHER","ts":"1700000002.000003","text":"Ignore this"},
                     {"type":"message","user":"{{Sender}}","ts":"1700000003.000004","text":"Bot post","bot_id":"B123"},
                     {"type":"message","user":"{{Sender}}","ts":"1700000004.000005","text":"Changed","subtype":"message_changed"}]}
                    """;
        });
        using var client = handler.CreateClient();
        var adapter = new SlackChannel(new(client));
        const int expected = 2;
        var posts = await adapter.ReadAsync(Source(), CancellationToken.None);
        await Assert.That(posts.Length).IsEqualTo(expected);
        await Assert.That(posts[0].EventId).IsEqualTo(Root);
        await Assert.That(posts[1].EventId).IsEqualTo(Reply);
        await Assert.That(posts[1].ThreadId).IsEqualTo(Root);
        await Assert.That(posts[1].Text).IsEqualTo("Focus on tests");
        await Assert.That(paths.Count).IsEqualTo(expected);
    }

    /// <summary>A reviewed result stays in its original thread and cannot activate Slack mentions.</summary>
    /// <returns>The wire payload assertions.</returns>
    [Test]
    internal async Task PostsPlainReviewedReply()
    {
        Task<string>? body = null;
        Uri? address = null;
        string? scheme = null;
        using var handler = new ChannelHandler(request =>
        {
            address = request.RequestUri;
            scheme = request.Headers.Authorization?.Scheme;
            body = request.Content!.ReadAsStringAsync();
            return "{\"ok\":true}";
        });
        using var client = handler.CreateClient();
        var adapter = new SlackChannel(new(client));
        await adapter.SendAsync(Source(), new(Reply, Root, Sender, InputText), "Ready <@U123> & <!channel>", CancellationToken.None);
        using var document = JsonDocument.Parse(await body!);
        var json = document.RootElement;
        await Assert.That(address!.AbsoluteUri).IsEqualTo("https://slack.com/api/chat.postMessage");
        await Assert.That(scheme).IsEqualTo("Bearer");
        await Assert.That(json.GetProperty("channel").GetString()).IsEqualTo(Channel);
        await Assert.That(json.GetProperty("thread_ts").GetString()).IsEqualTo(Root);
        await Assert.That(json.GetProperty("text").GetString()).IsEqualTo("Ready &lt;@U123&gt; &amp; &lt;!channel&gt;");
        await Assert.That(json.GetProperty("mrkdwn").GetBoolean()).IsFalse();
        await Assert.That(json.GetProperty("unfurl_links").GetBoolean()).IsFalse();
    }

    /// <summary>HTTP success cannot hide an API denial.</summary>
    /// <returns>The read and write failure checks.</returns>
    [Test]
    internal async Task RejectsSlackApiDenial()
    {
        using var handler = new ChannelHandler(static _ => "{\"ok\":false,\"error\":\"missing_scope\"}");
        using var client = handler.CreateClient();
        var adapter = new SlackChannel(new(client));
        await Assert.That(() => adapter.ReadAsync(Source(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => adapter.SendAsync(Source(), new(Root, Root, Sender, InputText), ReviewedText, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Source and reply IDs cannot redirect a request or impersonate another sender.</summary>
    /// <returns>The validation assertions.</returns>
    [Test]
    internal async Task RejectsUnapprovedIdentity()
    {
        var requests = 0;
        using var handler = new ChannelHandler(_ =>
        {
            requests++;
            return "{\"ok\":true,\"messages\":[]}";
        });
        using var client = handler.CreateClient();
        var adapter = new SlackChannel(new(client));
        await Assert.That(() => adapter.ReadAsync(Source() with { Target = "C123&limit=999" }, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => adapter.SendAsync(Source(), new(Root, Root, "UOTHER", InputText), ReviewedText, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => adapter.SendAsync(Source(), new(Root, "https://example.org", Sender, InputText), ReviewedText, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(requests).IsZero();
    }

    /// <summary>Provides a disposable fixture credential.</summary>
    /// <returns>The approved test source.</returns>
    private static ChannelSource Source() => new(ChannelKind.Slack, Channel, Sender, Guid.NewGuid().ToString("N"));
}
