// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text.Json;

namespace AgentGrid.App.Services.Trackers;

/// <summary>Bounds tracker responses and translates throttling without replaying writes.</summary>
/// <param name="client">A transport with redirects and cookies disabled.</param>
/// <param name="clock">Optional service clock.</param>
internal sealed class TrackerHttp(HttpClient client, TimeProvider? clock = null)
{
    /// <summary>Maximum response per page.</summary>
    private const int MaximumBytes = 8 * 1024 * 1024;

    /// <summary>Reads a JSON or empty response.</summary>
    /// <param name="request">Request with account-specific headers.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The response body.</returns>
    /// <exception cref="InvalidOperationException">The request failed.</exception>
    /// <exception cref="TrackerLimitException">The service requested backoff.</exception>
    internal async Task<JsonElement> ReadAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri is not { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 })
        {
            throw new InvalidOperationException("Choose a secure tracker endpoint without embedded credentials.");
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests || IsForbiddenLimit(response))
        {
            throw Limited(response);
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return default;
        }

        await response.Content.LoadIntoBufferAsync(MaximumBytes, token).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (bytes.AsSpan().IndexOf("RATELIMITED"u8) >= 0)
            {
                throw Limited(response);
            }

            throw new InvalidOperationException($"Tracker returned HTTP {(int)response.StatusCode}. Check access and refresh before retrying.");
        }

        return Decode(bytes, response);
    }

    /// <summary>Checks authenticated GitHub primary and secondary limits.</summary>
    /// <param name="response">Service response.</param>
    /// <returns>Whether the forbidden response indicates a rate limit.</returns>
    private static bool IsForbiddenLimit(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            return false;
        }

        return response.Headers.RetryAfter is not null || (response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) && string.Concat(values) == "0");
    }

    /// <summary>Reads the first GraphQL failure before permitting partial data.</summary>
    /// <param name="bytes">Bounded JSON.</param>
    /// <param name="response">Headers with delay hints.</param>
    /// <returns>The response.</returns>
    /// <exception cref="TrackerLimitException">A GraphQL limit was reached.</exception>
    /// <exception cref="InvalidOperationException">The result was incomplete.</exception>
    private JsonElement Decode(byte[] bytes, HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            if (errors.GetRawText().Contains("RATE_LIMIT", StringComparison.OrdinalIgnoreCase) || errors.GetRawText().Contains("RATELIMIT", StringComparison.OrdinalIgnoreCase))
            {
                throw Limited(response);
            }

            throw new InvalidOperationException("Tracker reported an incomplete operation. Refresh to verify its current state.");
        }

        return root.Clone();
    }

    /// <summary>Converts server hints into a retry deadline.</summary>
    /// <param name="response">Throttled response.</param>
    /// <returns>The backoff signal.</returns>
    private TrackerLimitException Limited(HttpResponseMessage response)
    {
        var hint = response.Headers.RetryAfter;
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(string.Concat(values), System.Globalization.CultureInfo.InvariantCulture, out var epoch)
            && epoch > now.ToUnixTimeSeconds() && epoch <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return new(DateTimeOffset.FromUnixTimeSeconds(epoch));
        }

        var delay = hint?.Delta ?? TimeSpan.FromMinutes(1);
        return new(hint?.Date ?? now.Add(delay));
    }
}
