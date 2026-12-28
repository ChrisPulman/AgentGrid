// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Bounds provider replies and avoids exposing request URLs in errors.</summary>
/// <param name="client">Non-redirecting HTTP client.</param>
internal sealed class ChannelHttp(HttpClient client)
{
    /// <summary>Largest provider response in bytes.</summary>
    private const int Maximum = 4 * 1024 * 1024;

    /// <summary>Reads one bounded JSON response.</summary>
    /// <param name="request">Prepared service request.</param>
    /// <param name="token">Stops retrieval.</param>
    /// <returns>The parsed document root.</returns>
    internal async Task<JsonElement> ReadAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await ExecuteAsync(request, token).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(Maximum, token).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    /// <summary>Submits a message with no response body requirement.</summary>
    /// <param name="request">Prepared service request.</param>
    /// <param name="token">Stops transmission.</param>
    /// <returns>The request completion.</returns>
    internal async Task SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await ExecuteAsync(request, token).ConfigureAwait(false);
    }

    /// <summary>Rejects transport failures without copying service content.</summary>
    /// <param name="request">Prepared service request.</param>
    /// <param name="token">Stops transmission.</param>
    /// <returns>A successful HTTP response.</returns>
    /// <exception cref="InvalidOperationException">The service refused the request.</exception>
    private async Task<HttpResponseMessage> ExecuteAsync(HttpRequestMessage request, CancellationToken token)
    {
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var status = response.StatusCode;
        response.Dispose();
        throw new InvalidOperationException($"Service returned HTTP {(int)status}. Check the target, account permissions and rate limits.");
    }
}
