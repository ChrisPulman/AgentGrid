// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks GitHub's issue and sender boundaries with local API responses.</summary>
internal sealed class GitHubChannelTests
{
    /// <summary>The approved issue identity.</summary>
    private const string Target = "example/platform#17";

    /// <summary>The approved immutable user ID.</summary>
    private const string Sender = "42";

    /// <summary>Filters other senders, bots and forged issue identities.</summary>
    /// <returns>The read assertions.</returns>
    [Test]
    internal async Task ReadsOnlyApprovedHumanComments()
    {
        const string response = """
            [
              {"id":101,"body":"Review the change","issue_url":"https://api.github.com/repos/example/platform/issues/17","user":{"id":42,"type":"User"}},
              {"id":102,"body":"Other sender","issue_url":"https://api.github.com/repos/example/platform/issues/17","user":{"id":43,"type":"User"}},
              {"id":103,"body":"Automated comment","issue_url":"https://api.github.com/repos/example/platform/issues/17","user":{"id":42,"type":"Bot"}},
              {"id":104,"body":"Other issue","issue_url":"https://api.github.com/repos/example/platform/issues/18","user":{"id":42,"type":"User"}}
            ]
            """;
        string? address = null;
        string? auth = null;
        var source = Source();
        using var handler = new ChannelHandler(request =>
        {
            address = request.RequestUri!.AbsoluteUri;
            auth = request.Headers.Authorization?.Parameter;
            return response;
        });
        using var client = handler.CreateClient();
        var channel = new GitHubChannel(new(client));
        var posts = await channel.ReadAsync(source, CancellationToken.None);
        await Assert.That(posts.Length).IsEqualTo(1);
        await Assert.That(posts[0]).IsEqualTo(new("101", Target, Sender, "Review the change"));
        await Assert.That(address).IsEqualTo("https://api.github.com/repos/example/platform/issues/17/comments?per_page=100&page=1");
        await Assert.That(auth).IsEqualTo(source.Credential);
    }

    /// <summary>Uses another page when GitHub returns a full page.</summary>
    /// <returns>The pagination assertions.</returns>
    [Test]
    internal async Task ReadsNextPage()
    {
        const int pages = 2;
        const int pageSize = 100;
        List<string> entries = [];
        for (var index = 0; index < pageSize; index++)
        {
            entries.Add("""{"id":101,"body":"Read","issue_url":"https://api.github.com/repos/example/platform/issues/17","user":{"id":42,"type":"User"}}""");
        }

        var calls = 0;
        using var handler = new ChannelHandler(_ =>
        {
            calls++;
            return calls == 1 ? $"[{string.Join(',', entries)}]" : "[]";
        });
        using var client = handler.CreateClient();
        var posts = await new GitHubChannel(new(client)).ReadAsync(Source(), CancellationToken.None);
        await Assert.That(calls).IsEqualTo(pages);
        await Assert.That(posts.Length).IsEqualTo(pageSize);
    }

    /// <summary>Serializes the reviewed text and refuses a changed destination.</summary>
    /// <returns>The send and scope assertions.</returns>
    [Test]
    internal async Task SendsOnlyToReviewedIssue()
    {
        Task<string>? body = null;
        string? address = null;
        using var handler = new ChannelHandler(request =>
        {
            address = request.RequestUri!.AbsoluteUri;
            body = request.Content!.ReadAsStringAsync();
            return "{}";
        });
        using var client = handler.CreateClient();
        var source = Source();
        var channel = new GitHubChannel(new(client));
        var post = new ChannelPost("101", Target, Sender, "Request");
        const string text = "Reviewed \"result\"\nDetails";
        await channel.SendAsync(source, post, text, CancellationToken.None);
        using var document = JsonDocument.Parse(await body!);
        await Assert.That(document.RootElement.GetProperty(nameof(body)).GetString()).IsEqualTo(text);
        await Assert.That(address).IsEqualTo("https://api.github.com/repos/example/platform/issues/17/comments");
        await Assert.That(() => channel.SendAsync(source, post with { ThreadId = "example/platform#18" }, text, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => channel.SendAsync(source, post with { Sender = "43" }, text, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Refuses arbitrary hosts, traversal and mutable login names before HTTP.</summary>
    /// <param name="target">The proposed issue identity.</param>
    /// <param name="sender">The proposed sender.</param>
    /// <returns>The refusal assertions.</returns>
    [Test]
    [Arguments("https://evil.invalid/platform#17", Sender)]
    [Arguments("example/../platform#17", Sender)]
    [Arguments("example/platform#0", Sender)]
    [Arguments(Target, "alice")]
    internal async Task RefusesInvalidScope(string target, string sender)
    {
        var calls = 0;
        using var handler = new ChannelHandler(_ =>
        {
            calls++;
            return "[]";
        });
        using var client = handler.CreateClient();
        var source = Source() with { Target = target, Sender = sender };
        await Assert.That(() => new GitHubChannel(new(client)).ReadAsync(source, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(calls).IsZero();
    }

    /// <summary>Builds a local credential without embedding one in fixtures.</summary>
    /// <returns>The approved source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ChannelSource Source() => new(ChannelKind.GitHub, Target, Sender, Secrets.CreateToken());
}
