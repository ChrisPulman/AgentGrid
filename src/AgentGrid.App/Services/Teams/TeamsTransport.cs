// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>Shares only the connection pool. Authorization and session headers belong to a single request.</summary>
/// <param name="address">Relay base URL.</param>
/// <param name="key">Master credential.</param>
internal sealed class TeamsTransport(Uri address, string key)
{
    /// <summary>Maximum permitted response size in bytes.</summary>
    private const int BodyLimit = 128 * 1024;

    /// <summary>Request deadline in seconds.</summary>
    private const int RequestSeconds = 10;

    /// <summary>Shared pool with no cookies and no redirects.</summary>
    private static readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true })
    {
        MaxResponseContentBufferSize = BodyLimit,
        Timeout = TimeSpan.FromSeconds(RequestSeconds),
    };

    /// <summary>Lease identity for this grant session.</summary>
    private readonly string _session = Guid.NewGuid().ToString("N");

    /// <summary>Posts to a fixed relative path under the configured relay.</summary>
    /// <param name="path">Relative path.</param>
    /// <param name="content">Optional JSON payload.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>The bounded response.</returns>
    internal async Task<HttpResponseMessage> PostAsync(string path, HttpContent? content, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, path)) { Content = content };
        request.Headers.Authorization = new("Bearer", key);
        request.Headers.Add("X-AgentGrid-Session", _session);
        return await _client.SendAsync(request, token);
    }
}
