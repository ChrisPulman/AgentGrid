// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Engine.Browser;

namespace AgentGrid.Tests;

/// <summary>Checks sanitized and bounded CDP developer diagnostics.</summary>
internal sealed class BrowserDiagnosticsTests
{
    /// <summary>The console event under test.</summary>
    private const string ConsoleEvent = "Runtime.consoleAPICalled";

    /// <summary>Retains primitive messages but excludes remote objects and sensitive fields.</summary>
    /// <returns>The asynchronous assertion.</returns>
    [Test]
    internal async Task SanitizesConsoleValues()
    {
        var diagnostics = new BrowserDiagnostics();
        Observe(diagnostics, ConsoleEvent, """
            {"args":[{"value":"hello\nworld"},{"value":42},{"value":"password=private"},
            {"type":"object","description":"private object"},{"value":"https://user:private@example.com/?q=private"}],
            "stackTrace":{"description":"private stack"}}
            """);
        await Assert.That(diagnostics.ConsoleLog).IsEqualTo("console hello world 42 [redacted] [object] [address omitted]");
    }

    /// <summary>Network diagnostics omit credentials, query, fragments, headers, and response bodies.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    internal async Task StripsPrivateNetworkData()
    {
        var diagnostics = new BrowserDiagnostics();
        Observe(diagnostics, "Network.requestWillBeSent", """
            {"request":{"method":"GET","url":"https://user:private@example.com/path?q=private#private","headers":{"Cookie":"private"},"postData":"private"}}
            """);
        Observe(diagnostics, "Network.responseReceived", """
            {"response":{"status":200,"url":"https://example.com/path?q=private","headers":{"Set-Cookie":"private"}}}
            """);
        Observe(diagnostics, "Network.loadingFailed", """{"errorText":"private"}""");
        await Assert.That(diagnostics.NetworkLog).IsEqualTo("request GET https://example.com/path\nresponse 200 https://example.com/path\nrequest failed");
    }

    /// <summary>Exception details and unknown or malformed events cannot leak remote object contents.</summary>
    /// <returns>The asynchronous assertion.</returns>
    [Test]
    internal async Task IgnoresExceptionObjects()
    {
        var diagnostics = new BrowserDiagnostics();
        Observe(diagnostics, "Runtime.exceptionThrown", """
            {"exceptionDetails":{"text":"Uncaught","exception":{"description":"private stack"},"stackTrace":{"private":"secret"}}}
            """);
        Observe(diagnostics, "Other.event", """{"private":"secret"}""");
        Observe(diagnostics, ConsoleEvent, "null");
        await Assert.That(diagnostics.ConsoleLog).IsEqualTo("exception Uncaught\nconsole ");
    }

    /// <summary>Buffers remain bounded and support atomic reset.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    internal async Task BoundsAndClearsBuffers()
    {
        var diagnostics = new BrowserDiagnostics();
        const int messageLength = 1000;
        const int eventCount = 500;
        const int maximumLines = 200;
        const int maximumLineLength = 512;
        var payload = JsonSerializer.Serialize(new { args = new[] { new { value = new string('x', messageLength) } } });
        _ = Parallel.For(0, eventCount, _ => Observe(diagnostics, ConsoleEvent, payload));
        var lines = diagnostics.ConsoleLog.Split('\n');
        await Assert.That(lines.Length).IsEqualTo(maximumLines);
        foreach (var line in lines)
        {
            await Assert.That(line.Length <= maximumLineLength).IsTrue();
        }

        diagnostics.Clear();
        await Assert.That(diagnostics.ConsoleLog).IsEqualTo(string.Empty);
        await Assert.That(diagnostics.NetworkLog).IsEqualTo(string.Empty);
    }

    /// <summary>Delivers a JSON fixture while its document is alive.</summary>
    /// <param name="diagnostics">The receiving diagnostics.</param>
    /// <param name="method">The CDP event name.</param>
    /// <param name="json">The event fixture.</param>
    private static void Observe(BrowserDiagnostics diagnostics, string method, string json)
    {
        using var document = JsonDocument.Parse(json);
        diagnostics.Observe(method, document.RootElement);
    }
}
