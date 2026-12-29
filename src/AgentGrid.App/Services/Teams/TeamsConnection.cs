// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text.Json;
using AgentGrid.Core.Teams;

namespace AgentGrid.App.Services.Teams;

/// <summary>Runs an outbound, session-scoped relay connection on the Master dispatcher.</summary>
/// <param name="host">Master operations.</param>
/// <param name="status">Connection status callback.</param>
internal sealed class TeamsConnection(ITeamsHost host, Action<string> status) : IDisposable
{
    /// <summary>Minimum random relay key length.</summary>
    private const int MinimumKey = 32;

    /// <summary>Delay between idle polls.</summary>
    private const int PollSeconds = 2;

    /// <summary>Back off after an unsuccessful poll.</summary>
    private const int RetrySeconds = 5;

    /// <summary>Stops delivery before the UI reports a disconnected session.</summary>
    private CancellationTokenSource? _lifetime;

    /// <inheritdoc/>
    public void Dispose()
    {
        var previous = _lifetime;
        _lifetime = null;
        previous?.Cancel();
        previous?.Dispose();
    }

    /// <summary>Checks the credential and transport before any request.</summary>
    /// <param name="url">Base relay address.</param>
    /// <param name="key">Relay credential.</param>
    /// <returns>Validated relay URI.</returns>
    /// <exception cref="ArgumentException">Invalid relay address or key.</exception>
    internal static Uri RelayAddress(string url, string key)
    {
        if (!Uri.TryCreate($"{url.TrimEnd('/')}/", UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
            || address.UserInfo.Length + address.Query.Length + address.Fragment.Length > 0 || key.Length < MinimumKey
            || !ValidKey(key))
        {
            throw new ArgumentException("Enter an HTTPS relay URL and a credential of at least 32 characters.");
        }

        return address;
    }

    /// <summary>Opens one connection using a private credential supplied for this session.</summary>
    /// <param name="url">Base HTTPS relay URL.</param>
    /// <param name="key">Master credential.</param>
    /// <param name="tenant">Entra tenant.</param>
    /// <param name="grants">Operator-approved users and project permissions.</param>
    /// <exception cref="ArgumentException">Configuration is incomplete.</exception>
    internal void Connect(string url, string key, Guid tenant, TeamsGrant[] grants)
    {
        var address = RelayAddress(url, key);
        if (tenant == Guid.Empty || grants.Length == 0)
        {
            throw new ArgumentException("Check the Teams URL, credentials, tenant and permissions.");
        }

        var router = new TeamsRouter(host, tenant, grants);
        Dispose();
        _lifetime = new();
        _ = RunAsync(new(address, key), router, _lifetime.Token);
    }

    /// <summary>Receives commands, then sends changes only to their original Teams conversation.</summary>
    /// <param name="client">Authenticated relay transport.</param>
    /// <param name="router">Session state.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The connection lifetime.</returns>
    internal async Task RunAsync(TeamsTransport client, TeamsRouter router, CancellationToken token)
    {
        status("Connecting to the Teams relay…");
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(PollSeconds));
            while (!token.IsCancellationRequested)
            {
                var delay = await ExchangeAsync(client, router, token);
                if (delay == 0)
                {
                    continue;
                }

                timer.Period = TimeSpan.FromSeconds(delay);
                _ = await timer.WaitForNextTickAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing the Master revokes local permissions immediately.
        }
        finally
        {
            await ReleaseAsync(client);
        }
    }

    /// <summary>Checks bearer credential characters.</summary>
    /// <param name="key">Relay key.</param>
    /// <returns>Whether the key is printable ASCII.</returns>
    private static bool ValidKey(string key)
    {
        foreach (var c in key)
        {
            if (!char.IsAscii(c) || char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Sends bounded JSON with explicit length.</summary>
    /// <param name="client">Authenticated session.</param>
    /// <param name="message">Routed update.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The completed delivery.</returns>
    private static async Task SendAsync(TeamsTransport client, TeamsOutbound message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(message, TeamsJson.Default.TeamsOutbound));
        content.Headers.ContentType = new("application/json");
        using var result = await client.PostAsync("master/reply", content, token);
        _ = result.EnsureSuccessStatusCode();
    }

    /// <summary>Deserializes one bounded activity.</summary>
    /// <param name="bytes">Wire response.</param>
    /// <returns>The received command.</returns>
    /// <exception cref="JsonException">Missing delivery.</exception>
    private static TeamsDelivery ReadDelivery(byte[] bytes) => JsonSerializer.Deserialize(bytes, TeamsJson.Default.TeamsDelivery) ?? throw new JsonException();

    /// <summary>Releases the session lease immediately if the relay is reachable.</summary>
    /// <param name="client">Authenticated client.</param>
    /// <returns>Lease release.</returns>
    private static async Task ReleaseAsync(TeamsTransport client)
    {
        try
        {
            using var response = await client.PostAsync("master/disconnect", null, CancellationToken.None);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            // The short relay lease expires without polling.
        }
    }

    /// <summary>Reports safe relay failures.</summary>
    /// <param name="code">Relay status.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void ReportFailure(HttpStatusCode code) => status(code == HttpStatusCode.Conflict
        ? "Another Master is connected. Waiting for it to disconnect."
        : "Relay refused the connection. Check the URL and credential.");

    /// <summary>Polls without retrying mutations or redirecting credentials.</summary>
    /// <param name="client">Pinned relay client.</param>
    /// <param name="router">Grant and thread scope.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>Delay before the next poll.</returns>
    private async Task<int> ExchangeAsync(TeamsTransport client, TeamsRouter router, CancellationToken token)
    {
        try
        {
            using var response = await client.PostAsync("master/poll", null, token);
            token.ThrowIfCancellationRequested();
            if (!response.IsSuccessStatusCode)
            {
                ReportFailure(response.StatusCode);
                return RetrySeconds;
            }

            var idle = response.StatusCode == HttpStatusCode.NoContent;
            if (!idle)
            {
                var bytes = await response.Content.ReadAsByteArrayAsync(token);
                var item = ReadDelivery(bytes);
                token.ThrowIfCancellationRequested();
                if (router.Receive(item) is { } reply)
                {
                    await SendAsync(client, new(item.Route, reply), token);
                }
            }

            token.ThrowIfCancellationRequested();
            foreach (var update in router.Updates())
            {
                await SendAsync(client, update, token);
            }

            token.ThrowIfCancellationRequested();
            status("Connected · Listening for authorized Teams messages");
            return idle ? PollSeconds : 0;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or IOException)
        {
            token.ThrowIfCancellationRequested();
            status("Exchange failed. Check the relay and task status before resending. Reconnecting…");
            return RetrySeconds;
        }
    }
}
