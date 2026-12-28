// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks Discord bot REST filtering and approved reply payloads.</summary>
internal sealed class DiscordChannelTests
{
    /// <summary>Fixture input text.</summary>
    private const string InputText = "Input";

    /// <summary>The approved channel.</summary>
    private const string Channel = "123456789012345678";

    /// <summary>The approved human.</summary>
    private const string Sender = "223456789012345678";

    /// <summary>The root message.</summary>
    private const string Root = "323456789012345678";

    /// <summary>The reply message.</summary>
    private const string Reply = "423456789012345678";

    /// <summary>Only the approved human and channel enter the task mapping.</summary>
    /// <returns>The accepted event assertions.</returns>
    [Test]
    internal async Task FiltersBotsUsersAndForeignReferences()
    {
        const string content = $$"""
            [
              {"id":"{{Root}}","channel_id":"{{Channel}}","type":0,"author":{"id":"{{Sender}}","bot":false},"content":"Review this"},
              {"id":"{{Reply}}","channel_id":"{{Channel}}","type":19,"author":{"id":"{{Sender}}"},"content":"Focus on tests",
               "message_reference":{"message_id":"{{Root}}","channel_id":"{{Channel}}"} },
              {"id":"523456789012345678","channel_id":"{{Channel}}","type":0,"author":{"id":"{{Sender}}","bot":true},"content":"Ignore bot"},
              {"id":"623456789012345678","channel_id":"999","type":0,"author":{"id":"{{Sender}}"},"content":"Foreign channel"},
              {"id":"723456789012345678","channel_id":"{{Channel}}","type":0,"author":{"id":"999"},"content":"Foreign user"},
              {"id":"823456789012345678","channel_id":"{{Channel}}","type":19,"author":{"id":"{{Sender}}"},"content":"Foreign reply",
               "message_reference":{"message_id":"{{Root}}","channel_id":"999"} },
              {"id":"923456789012345678","channel_id":"{{Channel}}","type":7,"author":{"id":"{{Sender}}"},"content":"System post"}
            ]
            """;
        using var handler = new ChannelHandler(static _ => content);
        using var client = handler.CreateClient();
        var adapter = new DiscordChannel(new(client));
        const int expected = 2;
        var posts = await adapter.ReadAsync(Source(), CancellationToken.None);
        await Assert.That(posts.Length).IsEqualTo(expected);
        await Assert.That(posts[0].EventId).IsEqualTo(Root);
        await Assert.That(posts[1].EventId).IsEqualTo(Reply);
        await Assert.That(posts[1].ThreadId).IsEqualTo(Root);
    }

    /// <summary>Reviewed content replies to the original message without mentioning anyone.</summary>
    /// <returns>The wire payload assertions.</returns>
    [Test]
    internal async Task RepliesWithMentionsDisabled()
    {
        Task<string>? body = null;
        Uri? address = null;
        string? scheme = null;
        using var handler = new ChannelHandler(request =>
        {
            address = request.RequestUri;
            scheme = request.Headers.Authorization?.Scheme;
            body = request.Content!.ReadAsStringAsync();
            return "{}";
        });
        using var client = handler.CreateClient();
        var adapter = new DiscordChannel(new(client));
        await adapter.SendAsync(Source(), new(Reply, Root, Sender, InputText), "Ready @everyone <@123>", CancellationToken.None);
        using var document = JsonDocument.Parse(await body!);
        var json = document.RootElement;
        await Assert.That(address!.AbsoluteUri).IsEqualTo($"https://discord.com/api/v10/channels/{Channel}/messages");
        await Assert.That(scheme).IsEqualTo("Bot");
        await Assert.That(json.GetProperty("message_reference").GetProperty("message_id").GetString()).IsEqualTo(Root);
        await Assert.That(json.GetProperty("message_reference").GetProperty("channel_id").GetString()).IsEqualTo(Channel);
        await Assert.That(json.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength()).IsZero();
        await Assert.That(json.GetProperty("allowed_mentions").GetProperty("replied_user").GetBoolean()).IsFalse();
    }

    /// <summary>Unsupported response shapes do not become messages.</summary>
    /// <returns>The refusal check.</returns>
    [Test]
    internal async Task RefusesUnexpectedResponse()
    {
        using var handler = new ChannelHandler(static _ => "{\"message\":\"Missing Access\"}");
        using var client = handler.CreateClient();
        var adapter = new DiscordChannel(new(client));
        await Assert.That(() => adapter.ReadAsync(Source(), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Invalid channels and reply identities fail before HTTP dispatch.</summary>
    /// <returns>The refusal checks.</returns>
    [Test]
    internal async Task RefusesInvalidIdentityAndOversizedReply()
    {
        const int oversized = 2001;
        var requests = 0;
        using var handler = new ChannelHandler(_ =>
        {
            requests++;
            return "[]";
        });
        using var client = handler.CreateClient();
        var adapter = new DiscordChannel(new(client));
        await Assert.That(() => adapter.ReadAsync(Source() with { Target = "123/../999" }, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => adapter.SendAsync(Source(), new(Root, Root, "999", InputText), "Reviewed", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => adapter.SendAsync(Source(), new(Root, Root, Sender, InputText), new('x', oversized), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(requests).IsZero();
    }

    /// <summary>Creates a disposable fixture credential.</summary>
    /// <returns>The approved source.</returns>
    private static ChannelSource Source() => new(ChannelKind.Discord, Channel, Sender, Guid.NewGuid().ToString("N"));
}
