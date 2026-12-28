// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks Telegram sender filtering, reply routing and non-destructive polling.</summary>
internal sealed class TelegramChannelTests
{
    /// <summary>Fixture review text.</summary>
    private const string ReviewText = "Review";

    /// <summary>The approved chat.</summary>
    private const string Chat = "-100123";

    /// <summary>The approved human sender.</summary>
    private const string Sender = "42";

    /// <summary>Only messages from the configured chat and sender become candidates.</summary>
    /// <returns>The update assertions.</returns>
    [Test]
    internal async Task FiltersUpdatesAndRetainsTopic()
    {
        const string json = """
            {"ok":true,"result":[
              {"update_id":101,"message":{"message_id":7,"message_thread_id":3,"chat":{"id":-100123},"from":{"id":42,"is_bot":false},"text":"Review this","reply_to_message":{"message_id":5}}},
              {"update_id":102,"message":{"message_id":8,"chat":{"id":-100124},"from":{"id":42,"is_bot":false},"text":"Other chat"}},
              {"update_id":103,"message":{"message_id":9,"chat":{"id":-100123},"from":{"id":43,"is_bot":false},"text":"Other sender"}},
              {"update_id":104,"message":{"message_id":10,"chat":{"id":-100123},"from":{"id":42,"is_bot":true},"text":"Bot"}},
              {"update_id":105,"edited_message":{"message_id":7,"chat":{"id":-100123},"from":{"id":42,"is_bot":false},"text":"Edited"}},
              {"update_id":106,"message":{"message_id":11,"chat":{"id":-100123},"from":{"id":42,"is_bot":false},"photo":[]}}
            ]}
            """;
        using var handler = new Handler(json);
        using var client = handler.CreateClient();
        var channel = new TelegramChannel(new(client));
        var posts = await channel.ReadAsync(Source(), CancellationToken.None);
        await Assert.That(posts.Length).IsEqualTo(1);
        await Assert.That(posts[0].EventId).IsEqualTo("101");
        await Assert.That(posts[0].ThreadId).IsEqualTo("3/5");
        await Assert.That(posts[0].Sender).IsEqualTo(Sender);
        await Assert.That(posts[0].Text).IsEqualTo("Review this");
        await Assert.That(handler.Url!.Host).IsEqualTo("api.telegram.org");
        await Assert.That(handler.Body).DoesNotContain("offset").And.DoesNotContain("allowed_updates");
    }

    /// <summary>Replies to the reviewed root message within the original forum topic.</summary>
    /// <param name="thread">A root message with or without a forum topic.</param>
    /// <param name="hasTopic">Whether a topic must be sent.</param>
    /// <returns>The reply assertions.</returns>
    [Test]
    [Arguments("3/5", true)]
    [Arguments("0/5", false)]
    internal async Task RepliesToExactMessage(string thread, bool hasTopic)
    {
        using var handler = new Handler("{\"ok\":true,\"result\":{\"message_id\":12}}");
        using var client = handler.CreateClient();
        var channel = new TelegramChannel(new(client));
        var post = new ChannelPost("101", thread, Sender, ReviewText);
        await channel.SendAsync(Source(), post, "Reviewed & ready", CancellationToken.None);
        var body = Uri.UnescapeDataString(handler.Body.Replace('+', ' '));
        await Assert.That(body).Contains($"chat_id={Chat}").And.Contains("text=Reviewed & ready");
        await Assert.That(body).Contains("\"message_id\":5").And.Contains("\"allow_sending_without_reply\":false");
        await Assert.That(body.Contains("message_thread_id=3", StringComparison.Ordinal)).IsEqualTo(hasTopic);
        await Assert.That(body).DoesNotContain("parse_mode");
    }

    /// <summary>API failures never include server descriptions or credentials in the error.</summary>
    /// <returns>The rejection assertions.</returns>
    [Test]
    internal async Task RejectsApiFailure()
    {
        using var handler = new Handler("{\"ok\":false,\"description\":\"private server value\"}");
        using var client = handler.CreateClient();
        var channel = new TelegramChannel(new(client));
        await Assert.That(() => channel.ReadAsync(Source(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => channel.SendAsync(Source(), new("101", "0/5", Sender, ReviewText), "Ready", CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Malformed destinations and injected reply IDs never reach HTTP.</summary>
    /// <param name="target">The proposed destination.</param>
    /// <param name="thread">The proposed reply target.</param>
    /// <param name="sender">The proposed sender.</param>
    /// <returns>The validation assertions.</returns>
    [Test]
    [Arguments("@publicchannel", "0/5", Sender)]
    [Arguments(Chat, "0/5&chat_id=9", Sender)]
    [Arguments(Chat, "0/5", "43")]
    internal async Task RejectsUnreviewedRoute(string target, string thread, string sender)
    {
        using var handler = new Handler("{}");
        using var client = handler.CreateClient();
        var channel = new TelegramChannel(new(client));
        var source = Source() with { Target = target };
        await Assert.That(() => channel.SendAsync(source, new("101", thread, sender, ReviewText), "Ready", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(handler.Url).IsNull();
    }

    /// <summary>Constructs an isolated fixture credential.</summary>
    /// <returns>The configured source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ChannelSource Source() => new(ChannelKind.Telegram, Chat, Sender, $"123:{Guid.NewGuid():N}");

    /// <summary>Captures API requests without using a real bot account.</summary>
    /// <param name="json">The fixture reply.</param>
    private sealed class Handler(string json) : HttpMessageHandler
    {
        /// <summary>Gets the destination.</summary>
        internal Uri? Url { get; private set; }

        /// <summary>Gets the encoded form.</summary>
        internal string Body { get; private set; } = string.Empty;

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri;
            Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
