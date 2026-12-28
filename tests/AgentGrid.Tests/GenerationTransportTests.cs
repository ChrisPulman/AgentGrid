// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentGrid.App.Services.Generation;

namespace AgentGrid.Tests;

/// <summary>Exercises reviewed generation through real loopback HTTP connections.</summary>
internal sealed class GenerationTransportTests
{
    /// <summary>The bounded test network timeout.</summary>
    private const int TestTimeoutSeconds = 10;

    /// <summary>The content length header prefix width.</summary>
    private const int ContentLengthOffset = 15;

    /// <summary>The HTTP success response status.</summary>
    private const int SuccessfulStatus = 200;

    /// <summary>The test response size budget.</summary>
    private const int ResponseLimit = 1_048_576;

    /// <summary>The test request reader buffer size.</summary>
    private const int ReaderBufferSize = 1024;

    /// <summary>A diagnostic marker that must never escape provider bodies.</summary>
    private const string SecretMarker = "SECRET";

    /// <summary>The selected test instruction.</summary>
    private const string Instruction = "instruction";

    /// <summary>The selected test source text.</summary>
    private const string Input = "input";

    /// <summary>Captures one real HTTP request and sends a deterministic response.</summary>
    /// <param name="listener">The active loopback listener.</param>
    /// <param name="status">The response status code.</param>
    /// <param name="body">The response body.</param>
    /// <returns>The captured request headers and body.</returns>
    internal static async Task<(string Headers, string Body)> RespondAsync(TcpListener listener, int status, string body)
    {
        using var listenerLifetime = listener;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TestTimeoutSeconds));
        using var client = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.Latin1, false, ReaderBufferSize, true);
        var headers = new StringBuilder();
        var length = 0;
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line)
        {
            _ = headers.AppendLine(line);
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line.AsSpan(ContentLengthOffset), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        var chars = new char[length];
        _ = await reader.ReadBlockAsync(chars, timeout.Token);
        var bytes = Encoding.UTF8.GetBytes(body);
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Response\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(response, timeout.Token);
        await stream.WriteAsync(bytes, timeout.Token);
        return (headers.ToString(), new string(chars));
    }

    /// <summary>The exact preview is sent and the assistant content is returned unchanged.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SendsExactReviewedRequest()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var target = Target(listener);
        var request = GenerationTransport.Prepare(target, "Explain \"carefully\"", "café\nselected text");
        var receive = RespondAsync(listener, SuccessfulStatus, "{\"choices\":[{\"message\":{\"content\":\"  result\\n\"}}]}");
        var result = await GenerationTransport.SendAsync(request, CancellationToken.None);
        var captured = await receive;
        await Assert.That(captured.Body).IsEqualTo(request.Json);
        await Assert.That(captured.Headers).Contains("POST /v1/chat/completions HTTP/1.1");
        await Assert.That(captured.Headers.Contains("Authorization", StringComparison.OrdinalIgnoreCase)).IsFalse();
        await Assert.That(result).IsEqualTo("  result\n");
    }

    /// <summary>Provider errors never include its body or credentials in surfaced failures.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="expected">The actionable error fragment.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(401, "authentication")]
    [Arguments(404, "model")]
    [Arguments(429, "rate limit")]
    [Arguments(302, "redirect")]
    [Arguments(500, "availability")]
    internal async Task ErrorsAreSafe(int status, string expected)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var request = GenerationTransport.Prepare(Target(listener), "summarize", "private input");
        var receive = RespondAsync(listener, status, "SECRET provider diagnostics private input");
        var error = await FailureAsync(request);
        await receive;
        await Assert.That(error).Contains(expected);
        await Assert.That(error.Contains(SecretMarker, StringComparison.Ordinal)).IsFalse();
        await Assert.That(error.Contains("private input", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Unsafe destinations are rejected before networking.</summary>
    /// <param name="endpoint">The rejected endpoint.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("http://localhost:8000/v1/chat/completions")]
    [Arguments("http://example.com/v1/chat/completions")]
    [Arguments("https://user:SECRET@example.com/chat")]
    [Arguments("https://example.com/chat?token=SECRET")]
    [Arguments("https://example.com/chat#SECRET")]
    internal async Task RejectsUnsafeEndpoint(string endpoint)
    {
        var error = string.Empty;
        try
        {
            _ = GenerationTransport.Prepare(new(endpoint, "model", string.Empty), Instruction, Input);
        }
        catch (InvalidOperationException exception)
        {
            error = exception.Message;
        }

        await Assert.That(error.Length > 0).IsTrue();
        await Assert.That(error.Contains(SecretMarker, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Malformed or empty responses produce bounded, safe diagnostics.</summary>
    /// <param name="body">The response body.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("SECRET invalid json")]
    [Arguments("{\"choices\":[]}")]
    [Arguments("{\"choices\":[{\"message\":{\"content\":null}}]}")]
    internal async Task RejectsInvalidResponses(string body)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var receive = RespondAsync(listener, SuccessfulStatus, body);
        var error = await FailureAsync(GenerationTransport.Prepare(Target(listener), Instruction, Input));
        await receive;
        await Assert.That(error).Contains("provider");
        await Assert.That(error.Contains(SecretMarker, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Credential lookup occurs after preparation and never includes a missing variable in errors.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingCredentialIsCheckedOnlyAtSend()
    {
        var variable = $"AGENTGRID_GENERATION_{Guid.NewGuid():N}";
        var target = new GenerationTarget("http://127.0.0.1:1/chat", "model", variable);
        var request = GenerationTransport.Prepare(target, Instruction, Input);
        var error = await FailureAsync(request);
        await Assert.That(error).Contains("environment variable");
        await Assert.That(error.Contains(variable, StringComparison.Ordinal)).IsFalse();
        await Assert.That(request.Json.Contains(variable, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Oversized responses stop at the fixed response budget.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedResponse()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var receive = RespondAsync(listener, SuccessfulStatus, new('x', ResponseLimit + 1));
        var error = await FailureAsync(GenerationTransport.Prepare(Target(listener), Instruction, Input));
        try
        {
            await receive;
        }
        catch (IOException)
        {
            // The bounded client may close before the oversized body is written.
        }

        await Assert.That(error).Contains("1 MiB");
    }

    /// <summary>Creates a destination owned by the test listener.</summary>
    /// <param name="listener">The active loopback listener.</param>
    /// <returns>The exact test destination.</returns>
    private static GenerationTarget Target(TcpListener listener) =>
        new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1/chat/completions", "test-model", string.Empty);

    /// <summary>Captures a safe transport failure for TUnit assertions.</summary>
    /// <param name="request">The reviewed request.</param>
    /// <returns>The failure message, or empty text on unexpected success.</returns>
    private static async Task<string> FailureAsync(GenerationRequest request)
    {
        try
        {
            _ = await GenerationTransport.SendAsync(request, CancellationToken.None);
            return string.Empty;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }
}
