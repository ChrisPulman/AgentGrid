// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.App.Services.Trackers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Uses a deterministic service to exercise transport error handling.</summary>
internal sealed class TrackerHttpTests
{
    /// <summary>Fake API destination.</summary>
    private const string Address = "https://example.org/issues";

    /// <summary>Checks that throttling never replays mutations.</summary>
    /// <returns>The response checks.</returns>
    [Test]
    internal async Task RetryAfter()
    {
        var time = new ManualTime();
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new(TimeSpan.FromMinutes(1));
        using var handler = new Reply(response);
        using var client = handler.CreateClient();
        var http = new TrackerHttp(client, time);
        using var request = new HttpRequestMessage(HttpMethod.Post, Address);
        var error = await Assert.That(() => http.ReadAsync(request, CancellationToken.None)).Throws<TrackerLimitException>();
        await Assert.That(error?.Retry).IsEqualTo(time.GetUtcNow().AddMinutes(1));
        await Assert.That(handler.Calls).IsEqualTo(1);
    }

    /// <summary>GraphQL errors invalidate even a partial success response.</summary>
    /// <returns>The refusal.</returns>
    [Test]
    internal async Task GraphLimit()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":{},"errors":[{"type":"RATE_LIMITED"}]}""") };
        using var handler = new Reply(response);
        using var client = handler.CreateClient();
        var http = new TrackerHttp(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, Address);
        await Assert.That(() => http.ReadAsync(request, CancellationToken.None)).Throws<TrackerLimitException>();
    }

    /// <summary>Rejects insecure destinations before sending headers.</summary>
    /// <returns>The refusal.</returns>
    [Test]
    internal async Task RequiresHttps()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        using var handler = new Reply(response);
        using var client = handler.CreateClient();
        var http = new TrackerHttp(client);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://example.org/issues");
        await Assert.That(() => http.ReadAsync(request, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Calls).IsZero();
    }

    /// <summary>Returns one controlled response.</summary>
    /// <param name="response">Fake response.</param>
    private sealed class Reply(HttpResponseMessage response) : HttpMessageHandler
    {
        /// <summary>Gets the number of requests.</summary>
        internal int Calls { get; private set; }

        /// <summary>Creates an isolated client.</summary>
        /// <returns>Test client.</returns>
        internal HttpClient CreateClient() => new(this, false);

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(response);
        }
    }
}
