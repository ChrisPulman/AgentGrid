// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentGrid.App.Services.Automation;

namespace AgentGrid.Tests;

/// <summary>Exercises the real loopback webhook transport without external services.</summary>
/// <remarks>The shared key covers HTTP prefix registration and the shutdown test's same-port rebind.</remarks>
[NotInParallel(nameof(AutomationListener))]
internal sealed class AutomationListenerTests
{
    /// <summary>The protocol route.</summary>
    private const string Route = "/agentgrid/hooks/";

    /// <summary>The test delivery identifier.</summary>
    private const string Delivery = "isolated-test-delivery";

    /// <summary>The test event.</summary>
    private const string Event = "issues";

    /// <summary>The protocol media type.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>The hexadecimal SHA256 digest length.</summary>
    private const int DigestLength = 64;

    /// <summary>A bounded test deadline.</summary>
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(15);

    /// <summary>The transport preserves raw bytes and forwards the processor status.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ForwardsDeliveryAndStatus()
    {
        var port = FreePort();
        var routeId = Guid.NewGuid();
        HookRequest? received = null;
        await using var listener = new AutomationListener(port, request =>
        {
            received = request;
            return Task.FromResult((int)HttpStatusCode.Accepted);
        });
        using var client = Client();
        using var request = Request(port, $"{routeId:N}");
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        await Assert.That(received).IsNotNull();
        await Assert.That(received!.RouteId).IsEqualTo(routeId);
        await Assert.That(received.Delivery).IsEqualTo(Delivery);
        await Assert.That(received.Event).IsEqualTo(Event);
        await Assert.That(received.Signature).IsEqualTo(Signature());
        await Assert.That(Encoding.UTF8.GetString(received.Body)).IsEqualTo("{\"value\":\"é\"}");
        await Assert.That(await response.Content.ReadAsStringAsync()).IsEmpty();
    }

    /// <summary>Noncanonical routes cannot dispatch a delivery.</summary>
    /// <param name="suffix">The untrusted route suffix.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments("not-a-route")]
    [Arguments("00000000-0000-0000-0000-000000000001")]
    [Arguments("00000000000000000000000000000001/extra")]
    [Arguments("00000000000000000000000000000001?query=value")]
    internal async Task RejectsNoncanonicalRoutes(string suffix)
    {
        var port = FreePort();
        var calls = 0;
        await using var listener = new AutomationListener(port, request =>
        {
            calls++;
            return Task.FromResult((int)HttpStatusCode.Accepted);
        });
        using var client = Client();
        using var request = Request(port, suffix);
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Browser, missing, duplicate and non-JSON headers are rejected before processing.</summary>
    /// <param name="variation">The invalid header variation.</param>
    /// <param name="expected">The response status.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments("origin", HttpStatusCode.Forbidden)]
    [Arguments("missing", HttpStatusCode.BadRequest)]
    [Arguments("duplicate", HttpStatusCode.BadRequest)]
    [Arguments("media", HttpStatusCode.UnsupportedMediaType)]
    [Arguments("encoding", HttpStatusCode.UnsupportedMediaType)]
    [Arguments("method", HttpStatusCode.NotFound)]
    internal async Task RejectsInvalidHeaders(string variation, HttpStatusCode expected)
    {
        var port = FreePort();
        var calls = 0;
        await using var listener = new AutomationListener(port, request =>
        {
            calls++;
            return Task.FromResult((int)HttpStatusCode.Accepted);
        });
        using var client = Client();
        using var request = Request(port, $"{Guid.NewGuid():N}");
        switch (variation)
        {
            case "origin":
            {
                request.Headers.Add("Origin", "https://example.invalid");
                break;
            }

            case "missing":
            {
                _ = request.Headers.Remove("X-Hub-Signature-256");
                break;
            }

            case "duplicate":
            {
                request.Headers.Add("X-GitHub-Delivery", "second-delivery");
                break;
            }

            case "media":
            {
                request.Content!.Headers.ContentType = new("application/json-invalid");
                break;
            }

            case "encoding":
            {
                request.Content!.Headers.ContentEncoding.Add("gzip");
                break;
            }

            case "method":
            {
                request.Method = HttpMethod.Put;
                break;
            }
        }

        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(expected);
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Declared oversized bodies never reach the processor.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsOversizedBody()
    {
        var port = FreePort();
        var calls = 0;
        await using var listener = new AutomationListener(port, request =>
        {
            calls++;
            return Task.FromResult((int)HttpStatusCode.Accepted);
        });
        using var client = Client();
        using var request = Request(port, $"{Guid.NewGuid():N}");
        request.Content!.Dispose();
        request.Content = new StringContent(new string('x', HookValidator.MaxBytes + 1), Encoding.UTF8, JsonMediaType);
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.RequestEntityTooLarge);
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Processor failures produce empty safe responses and do not stop the accept loop.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ContainsProcessorFailures()
    {
        var port = FreePort();
        await using var listener = new AutomationListener(port, static request => throw new InvalidOperationException("private request detail"));
        using var client = Client();
        using var request = Request(port, $"{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.InternalServerError);
        await Assert.That(await response.Content.ReadAsStringAsync()).IsEmpty();
        using var second = Request(port, "invalid");
        using var next = await client.SendAsync(second);
        await Assert.That(next.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    /// <summary>Shutdown interrupts an incomplete upload and releases the configured listener prefix.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task StopsDuringIncompleteUpload()
    {
        var port = FreePort();
        var calls = 0;
        var listener = new AutomationListener(port, request =>
        {
            calls++;
            return Task.FromResult((int)HttpStatusCode.Accepted);
        });
        try
        {
            using var socket = new TcpClient();
            await socket.ConnectAsync(IPAddress.Loopback, port);
            var headers = Encoding.ASCII.GetBytes($"POST {Route}{Guid.NewGuid():N} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n"
                + $"Content-Type: application/json\r\nContent-Length: 100\r\nX-GitHub-Delivery: {Delivery}\r\n"
                + $"X-GitHub-Event: {Event}\r\nX-Hub-Signature-256: {Signature()}\r\n\r\n{{");
            await socket.GetStream().WriteAsync(headers);
            await listener.DisposeAsync().AsTask().WaitAsync(_timeout);
            await Assert.That(calls).IsEqualTo(0);
            await using var replacement = new AutomationListener(port, static request => Task.FromResult((int)HttpStatusCode.Accepted));
            using var client = Client();
            using var request = Request(port, $"{Guid.NewGuid():N}");
            using var response = await client.SendAsync(request);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        }
        finally
        {
            await listener.DisposeAsync();
        }
    }

    /// <summary>Creates an isolated transport without system proxy routing.</summary>
    /// <returns>The client.</returns>
    private static HttpClient Client() => new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = _timeout };

    /// <summary>Finds a candidate loopback port. Disposing the probe releases it before HTTP registration.</summary>
    /// <returns>The ephemeral port.</returns>
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Creates a syntactically valid isolated delivery signature.</summary>
    /// <returns>The test signature.</returns>
    private static string Signature() => $"sha256={new string('a', DigestLength)}";

    /// <summary>Creates an unsigned fixture for transport-only processing.</summary>
    /// <param name="port">The local port.</param>
    /// <param name="suffix">The route identifier or invalid suffix.</param>
    /// <returns>The disposable request.</returns>
    private static HttpRequestMessage Request(int port, string suffix)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"http://127.0.0.1:{port}{Route}{suffix}")) { Content = new StringContent("{\"value\":\"é\"}", Encoding.UTF8, JsonMediaType) };
        request.Headers.Add("X-GitHub-Delivery", Delivery);
        request.Headers.Add("X-GitHub-Event", Event);
        request.Headers.Add("X-Hub-Signature-256", Signature());
        return request;
    }
}
