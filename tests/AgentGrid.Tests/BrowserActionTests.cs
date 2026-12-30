// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using AgentGrid.App.Services.Browsing;
using AgentGrid.App.Views;
using AgentGrid.Engine.Browser;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Exercises fixed agent browser actions against an isolated Chromium process.</summary>
[NotInParallel]
internal sealed class BrowserActionTests
{
    /// <summary>Opt-in path to Chromium.</summary>
    private const string BrowserVariable = "AGENTGRID_PREVIEW_BROWSER";

    /// <summary>Capture request for the current viewport.</summary>
    private const string ScreenshotRequest = """["screenshot"]""";

    /// <summary>The synthetic page viewport width.</summary>
    private const int ViewportWidth = 640;

    /// <summary>The synthetic page viewport height.</summary>
    private const int ViewportHeight = 480;

    /// <summary>The bounded integration test duration.</summary>
    private const int TimeoutSeconds = 60;

    /// <summary>The observation interval for browser events.</summary>
    private const int EventDelayMilliseconds = 20;

    /// <summary>The fixed structural inspection action.</summary>
    private const string InspectRequest = """["inspect"]""";

    /// <summary>Plain shortcuts reach the DOM and composed text is inserted exactly once.</summary>
    /// <returns>The keyboard integration check.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ForwardsPhysicalKeysAndCommittedText() => HeadlessApp.RunAsync(static async () =>
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to run the keyboard check.");
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        var token = timeout.Token;
        await using var fixture = new LoopbackPages();
        await using var browser = new BrowserSession();
        await browser.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Keyboard")), token);
        var tab = await browser.OpenAsync(new(fixture.Address, "keys"), ViewportWidth, ViewportHeight, token);
        await WaitForTitleAsync(browser, tab, "ready", token);
        var image = Convert.FromBase64String(await ExecuteAsync(browser, tab, ScreenshotRequest, token));
        using var canvas = new BrowserCanvas();
        var input = new List<(string Method, JsonObject Arguments)>();
        canvas.Key += args => input.Add(("Input.dispatchKeyEvent", args));
        canvas.Insert += text => input.Add(("Input.insertText", new() { [nameof(text)] = text }));
        canvas.Present(image, ViewportWidth, ViewportHeight);
        var window = new Window { Width = ViewportWidth, Height = ViewportHeight, Content = canvas };
        window.Show();
        try
        {
            _ = canvas.Focus();
            window.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
            window.KeyTextInput("aé");
            window.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, null);
            foreach (var (method, arguments) in input)
            {
                await browser.InputAsync(tab, method, arguments, token);
            }

            await WaitForTitleAsync(browser, tab, "a-KeyA:a:aé", token);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Navigation, inspection, clicking, typing and screenshots operate on the selected tab.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task ExecutesFixedActionsInSelectedTab()
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to an installed Chromium executable for browser action integration tests.");
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        var token = timeout.Token;
        await using var fixture = new LoopbackPages();
        await using var browser = new BrowserSession();
        await browser.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Actions")), token);
        var tab = await browser.OpenAsync(fixture.Address, ViewportWidth, ViewportHeight, token);
        var other = await browser.OpenAsync(fixture.Address, ViewportWidth, ViewportHeight, token);

        await Assert.That(await ExecuteAsync(browser, tab, """["status"]""", token)).Contains("approved origin");
        var inspection = await ExecuteAsync(browser, tab, InspectRequest, token);
        await Assert.That(inspection).Contains("BUTTON x=");
        await Assert.That(inspection.Contains("fixture-private-value", StringComparison.Ordinal)).IsFalse();
        _ = await ExecuteAsync(browser, tab, """["click","100","155"]""", token);
        await WaitForTitleAsync(browser, tab, "clicked", token);
        _ = await ExecuteAsync(browser, tab, """["click","100","35"]""", token);
        _ = await ExecuteAsync(browser, tab, """["type","hello fixture"]""", token);
        await WaitForTitleAsync(browser, tab, "typed:hello fixture", token);
        await Assert.That(other.Title).IsEqualTo("action-home");
        var image = Convert.FromBase64String(await ExecuteAsync(browser, tab, ScreenshotRequest, token));
        await Assert.That(image[0]).IsEqualTo((byte)0xff);
        await Assert.That(image[1]).IsEqualTo((byte)0xd8);
        _ = await ExecuteAsync(browser, tab, $"[\"navigate\",\"{new Uri(fixture.Address, "next")}\"]", token);
        await Assert.That(tab.Title).IsEqualTo("action-next");
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.That(() => ExecuteAsync(browser, tab, InspectRequest, canceled.Token)).Throws<OperationCanceledException>();
        await browser.CloseAsync(tab, token);
        await browser.CloseAsync(other, token);
    }

    /// <summary>Actions refuse private typing, file access, external redirects and downloads.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task EnforcesBrowserActionBoundaries()
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to an installed Chromium executable for browser action integration tests.");
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        var token = timeout.Token;
        await using var destination = new LoopbackPages();
        await using var fixture = new LoopbackPages(destination.Address);
        await using var browser = new BrowserSession();
        await browser.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Boundaries")), token);
        var tab = await browser.OpenAsync(new(fixture.Address, "private"), ViewportWidth, ViewportHeight, token);
        var inspection = await ExecuteAsync(browser, tab, InspectRequest, token);
        await Assert.That(inspection.Contains("fixture-private-value", StringComparison.Ordinal)).IsFalse();
        await Assert.That(() => BrowserAction.Parse("""["navigate","file:///private-workspace.html"]""", tab, ViewportWidth, ViewportHeight)).Throws<ArgumentException>();
        await Assert.That(() => ExecuteAsync(browser, tab, """["click","100","95"]""", token)).Throws<InvalidOperationException>();
        await Assert.That(() => ExecuteAsync(browser, tab, ScreenshotRequest, token)).Throws<InvalidOperationException>();
        await Assert.That(() => ExecuteAsync(browser, tab, """["type","should never be inserted"]""", token)).Throws<InvalidOperationException>();
        await Assert.That(() => ExecuteAsync(browser, tab, """["click","100","215"]""", token)).Throws<InvalidOperationException>();
        _ = await ExecuteAsync(browser, tab, """["status"]""", token);
        foreach (var file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
        {
            await Assert.That(Path.GetFileName(file).StartsWith("agentgrid-denied", StringComparison.Ordinal)).IsFalse();
            await Assert.That(Path.GetExtension(file)).IsNotEqualTo(".crdownload");
        }

        await Assert.That(() => ExecuteAsync(browser, tab, $"[\"navigate\",\"{new Uri(fixture.Address, "redirect")}\"]", token)).Throws<InvalidOperationException>();
        await WaitUntilAsync(() => tab.Blocked, token);
        await Assert.That(destination.RequestCount).IsEqualTo(0);
        await browser.CloseAsync(tab, token);
    }

    /// <summary>Parses and executes the same bounded action format used by agent tools.</summary>
    /// <param name="browser">The isolated process.</param>
    /// <param name="tab">The selected tab.</param>
    /// <param name="request">The action array.</param>
    /// <param name="token">The test deadline.</param>
    /// <returns>The action result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<string> ExecuteAsync(BrowserSession browser, BrowserTab tab, string request, CancellationToken token) =>
        browser.ExecuteAsync(tab, BrowserAction.Parse(request, tab, ViewportWidth, ViewportHeight), token);

    /// <summary>Refreshes the navigation history like the workspace frame pump until the title is visible.</summary>
    /// <param name="browser">The active browser.</param>
    /// <param name="tab">The selected tab.</param>
    /// <param name="expected">The exact title written by the fixture.</param>
    /// <param name="token">The bounded test lifetime.</param>
    /// <returns>The title observation.</returns>
    private static async Task WaitForTitleAsync(BrowserSession browser, BrowserTab tab, string expected, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(EventDelayMilliseconds));
        while (tab.Title != expected)
        {
            _ = await timer.WaitForNextTickAsync(token);
            await browser.LocationAsync(tab, token);
        }
    }

    /// <summary>Waits for asynchronously delivered browser events within the test deadline.</summary>
    /// <param name="condition">The event observation.</param>
    /// <param name="token">The bounded test lifetime.</param>
    /// <returns>The observation operation.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(EventDelayMilliseconds));
        while (!condition())
        {
            _ = await timer.WaitForNextTickAsync(token);
        }
    }

    /// <summary>Owns synthetic pages for fixed browser actions and denied navigation.</summary>
    private sealed class LoopbackPages : IAsyncDisposable
    {
        /// <summary>Report physical key events and the committed value independently.</summary>
        private const string KeyboardPage = """
            <!doctype html><title>ready</title>
            <input autofocus>
            <script>
            const field = document.querySelector('input');
            field.focus();
            const events = [];
            field.onkeydown = e => events.push(e.key + '-' + e.code);
            field.onkeyup = e => document.title = events.join(',') + ':' + e.key + ':' + field.value;
            </script>
            """;

        /// <summary>The HTTP header reader buffer size.</summary>
        private const int HeaderBufferSize = 1024;

        /// <summary>The listener bound to an operating-system-assigned port.</summary>
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        /// <summary>The fixture lifetime.</summary>
        private readonly CancellationTokenSource _stop = new();

        /// <summary>The accepted connection tasks.</summary>
        private readonly List<Task> _requests = [];

        /// <summary>The optional cross-origin redirect destination.</summary>
        private readonly Uri? _redirect;

        /// <summary>The accept loop.</summary>
        private readonly Task _server;

        /// <summary>The count of complete requests.</summary>
        private int _requestCount;

        /// <summary>Initializes a new instance of the <see cref="LoopbackPages"/> class.</summary>
        /// <param name="redirect">The destination used by the redirect route.</param>
        internal LoopbackPages(Uri? redirect = null)
        {
            _redirect = redirect;
            _listener.Start();
            Address = new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
            _server = ServeAsync();
        }

        /// <summary>Gets the fixture origin.</summary>
        internal Uri Address { get; }

        /// <summary>Gets the number of requests that reached the fixture.</summary>
        internal int RequestCount => Volatile.Read(ref _requestCount);

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _server;
            await Task.WhenAll(_requests);
            _listener.Dispose();
            _stop.Dispose();
        }

        /// <summary>Accepts connections without allowing speculative sockets to block requests.</summary>
        /// <returns>The fixture lifetime.</returns>
        private async Task ServeAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    _requests.Add(RespondAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
                }
            }
            catch (OperationCanceledException)
            {
                // Fixture disposal ends the accept loop.
            }
        }

        /// <summary>Returns an interactive page, a denied download or a cross-origin redirect.</summary>
        /// <param name="client">The accepted connection.</param>
        /// <returns>The response operation.</returns>
        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, HeaderBufferSize, true);
                    var request = await reader.ReadLineAsync(_stop.Token);
                    if (request is null)
                    {
                        return;
                    }

                    while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 })
                    {
                        // Consume request headers before returning the fixture page.
                    }

                    _ = Interlocked.Increment(ref _requestCount);
                    var path = request.Split(' ')[1];

                    var title = path == "/next" ? "action-next" : "action-home";
                    var body = $"<!doctype html><title>{title}</title><body>"
                        + "<input aria-label='Public message' style='position:absolute;left:20px;top:20px;width:200px;height:30px' "
                        + "oninput=\"document.title='typed:'+this.value\">"
                        + (path == "/private" ? "<input autofocus type='password' aria-label='Password' value='fixture-private-value' "
                            + "style='position:absolute;left:20px;top:80px;width:200px;height:30px'>" : string.Empty)
                        + "<button style='position:absolute;left:20px;top:140px;width:200px;height:30px' "
                        + "onclick=\"document.title='clicked'\">Action button</button>"
                        + "<a href='/download' download='agentgrid-denied.txt' "
                        + "style='position:absolute;left:20px;top:200px;width:200px;height:30px'>Download fixture</a></body>";
                    if (path == "/keys")
                    {
                        body = KeyboardPage;
                    }

                    var redirect = path == "/redirect" && _redirect is not null;
                    var status = redirect ? "302 Found" : "200 OK";
                    var headers = path == "/download" ? "Content-Disposition: attachment; filename=agentgrid-denied.txt\r\n" : string.Empty;
                    if (redirect)
                    {
                        headers += $"Location: {_redirect}\r\n";
                    }

                    var response = Encoding.UTF8.GetBytes(
                        $"HTTP/1.1 {status}\r\n{headers}Content-Type: text/html\r\nCache-Control: no-store\r\n"
                        + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");
                    await stream.WriteAsync(response, _stop.Token);
                }
                catch (OperationCanceledException)
                {
                    // Fixture disposal also ends speculative idle connections.
                }
                catch (IOException)
                {
                    // Browser cancellation can close a connection before its response completes.
                }
            }
        }
    }
}
