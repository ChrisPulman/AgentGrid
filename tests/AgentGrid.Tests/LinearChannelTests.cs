// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks Linear GraphQL scopes, pagination and reviewed comment threads.</summary>
internal sealed class LinearChannelTests
{
    /// <summary>The approved issue UUID.</summary>
    private const string Issue = "be48d103-b897-4b19-97b2-80b7f07d996d";

    /// <summary>The approved human UUID.</summary>
    private const string Sender = "1bed672f-9ab2-40ce-a758-de9b2aa8e8f7";

    /// <summary>The root discussion UUID.</summary>
    private const string Root = "3b506892-f3cd-48de-b845-5f709d767d7f";

    /// <summary>A reply UUID.</summary>
    private const string Child = "8bc3f9b3-c419-4895-a6db-d65358e5bd9c";

    /// <summary>Filters bots and other resources while preserving the exact root discussion.</summary>
    /// <returns>The pagination and identity assertions.</returns>
    [Test]
    internal async Task ReadsHumanThreadsAcrossPages()
    {
        const int expected = 2;
        var calls = 0;
        Task<string>? sent = null;
        string? address = null;
        using var handler = new ChannelHandler(request =>
        {
            address = request.RequestUri!.AbsoluteUri;
            sent = request.Content!.ReadAsStringAsync();
            calls++;
            return calls == 1
                ? Envelope($"{Comment(Root, null)}, {Comment(Guid.NewGuid().ToString(), null, bot: true)}, {Comment(Guid.NewGuid().ToString(), null, issue: Guid.NewGuid().ToString())}", true)
                : Envelope(Comment(Child, Root), false);
        });
        using var client = handler.CreateClient();
        var posts = await new LinearChannel(new(client)).ReadAsync(Source(), CancellationToken.None);
        await Assert.That(posts.Length).IsEqualTo(expected);
        await Assert.That(posts[0].ThreadId).IsEqualTo(Root);
        await Assert.That(posts[1].ThreadId).IsEqualTo(Root);
        await Assert.That(posts[1].EventId).IsEqualTo(Child);
        await Assert.That(calls).IsEqualTo(expected);
        await Assert.That(address).IsEqualTo("https://api.linear.app/graphql");
        using var query = JsonDocument.Parse(await sent!);
        await Assert.That(query.RootElement.GetProperty("variables").GetProperty("cursor").GetString()).IsEqualTo("next-page");
    }

    /// <summary>Sends reviewed text with issue and root comment variables.</summary>
    /// <returns>The exact destination and content assertions.</returns>
    [Test]
    internal async Task RepliesToOriginalRoot()
    {
        Task<string>? sent = null;
        string? auth = null;
        using var handler = new ChannelHandler(request =>
        {
            sent = request.Content!.ReadAsStringAsync();
            auth = request.Headers.Authorization?.ToString();
            return """{"data":{"commentCreate":{"success":true}}}""";
        });
        using var client = handler.CreateClient();
        var channel = new LinearChannel(new(client));
        var source = Source();
        var post = new ChannelPost(Child, Root, Sender, "Request");
        const string text = "Reviewed \"change\"\nMore details";
        await channel.SendAsync(source, post, text, CancellationToken.None);
        using var body = JsonDocument.Parse(await sent!);
        var variables = body.RootElement.GetProperty("variables");
        await Assert.That(variables.GetProperty("issue").GetString()).IsEqualTo(Issue);
        await Assert.That(variables.GetProperty("parent").GetString()).IsEqualTo(Root);
        await Assert.That(variables.GetProperty(nameof(body)).GetString()).IsEqualTo(text);
        await Assert.That(auth).IsEqualTo(source.Credential);
        await Assert.That(() => channel.SendAsync(source, post with { Sender = Guid.NewGuid().ToString() }, text, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Rejects GraphQL error responses and unsuccessful writes.</summary>
    /// <param name="response">The API response.</param>
    /// <returns>The rejection assertions.</returns>
    [Test]
    [Arguments("{\"errors\":[{\"message\":\"Access denied\"}],\"data\":{\"commentCreate\":{\"success\":true}}}")]
    [Arguments("{\"data\":{\"commentCreate\":{\"success\":false}}}")]
    internal async Task RejectsUnconfirmedMutation(string response)
    {
        using var handler = new ChannelHandler(_ => response);
        using var client = handler.CreateClient();
        var post = new ChannelPost(Child, Root, Sender, "Request");
        await Assert.That(() => new LinearChannel(new(client)).SendAsync(Source(), post, "Reviewed", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Refuses a different issue even if the API returns a successful envelope.</summary>
    /// <returns>The resource binding assertion.</returns>
    [Test]
    internal async Task RejectsWrongIssue()
    {
        var response = Envelope(string.Empty, false).Replace(Issue, Guid.NewGuid().ToString(), StringComparison.Ordinal);
        using var handler = new ChannelHandler(_ => response);
        using var client = handler.CreateClient();
        await Assert.That(() => new LinearChannel(new(client)).ReadAsync(Source(), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Refuses a stuck pagination cursor instead of processing a partial scan.</summary>
    /// <returns>The cursor assertion.</returns>
    [Test]
    internal async Task RejectsRepeatedCursor()
    {
        using var handler = new ChannelHandler(static _ => Envelope(string.Empty, true));
        using var client = handler.CreateClient();
        await Assert.That(() => new LinearChannel(new(client)).ReadAsync(Source(), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Creates one comment fixture with controlled author and resource identities.</summary>
    /// <param name="id">Comment UUID.</param>
    /// <param name="parent">Optional thread root.</param>
    /// <param name="bot">Whether an app authored the comment.</param>
    /// <param name="issue">Optional different issue UUID.</param>
    /// <returns>The API comment.</returns>
    private static string Comment(string id, string? parent, bool bot = false, string? issue = null)
    {
        var parentJson = parent is null ? "null" : $$"""{"id":"{{parent}}"}""";
        var actor = bot ? "{\"type\":\"integration\"}" : "null";
        return $$"""{"id":"{{id}}","body":"Review the change","botActor":{{actor}},"user":{"id":"{{Sender}}"},"issue":{"id":"{{issue ?? Issue}}"},"parent":{{parentJson}}}""";
    }

    /// <summary>Wraps a comment page in a successful GraphQL result.</summary>
    /// <param name="comments">The comment objects.</param>
    /// <param name="more">Whether another page exists.</param>
    /// <returns>The serialized envelope.</returns>
    private static string Envelope(string comments, bool more)
    {
        var info = $$"""{"hasNextPage":{{(more ? "true" : "false")}},"endCursor":"next-page"}""";
        return $$"""{"data":{"issue":{"id":"{{Issue}}","comments":{"nodes":[{{comments}}],"pageInfo":{{info}} } } } }""";
    }

    /// <summary>Builds a credential scoped to the fixture.</summary>
    /// <returns>The source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ChannelSource Source() => new(ChannelKind.Linear, Issue, Sender, Secrets.CreateToken());
}
