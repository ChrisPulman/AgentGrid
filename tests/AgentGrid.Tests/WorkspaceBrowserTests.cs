// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentGrid.App.Services.Browsing;
using AgentGrid.Engine.Browser;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises workspace browser isolation against real loopback HTTP pages.</summary>
[NotInParallel]
internal sealed class WorkspaceBrowserTests
{
    /// <summary>Opt-in path for integration tests.</summary>
    private const string BrowserVariable = "AGENTGRID_PREVIEW_BROWSER";

    /// <summary>Explains how to enable the real-browser tests.</summary>
    private const string BrowserRequirement = "Set AGENTGRID_PREVIEW_BROWSER to an installed Chromium executable for workspace browser integration tests.";

    /// <summary>The viewport width used by integration pages.</summary>
    private const int ViewportWidth = 640;

    /// <summary>The viewport height used by integration pages.</summary>
    private const int ViewportHeight = 480;

    /// <summary>The maximum integration test duration in seconds.</summary>
    private const int TimeoutSeconds = 60;

    /// <summary>The delay between observations of browser events in milliseconds.</summary>
    private const int EventDelayMilliseconds = 20;

    /// <summary>The page title indicating that no fixture cookie reached the server.</summary>
    private const string CookieAbsentTitle = "cookie-absent";

    /// <summary>A real Chromium session captures pages, diagnostics and isolated cookies.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task CapturesDiagnosticsAndIsolatesCookies()
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test(BrowserRequirement);
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        var token = timeout.Token;
        await using var fixture = new LoopbackPages();
        await using var first = new BrowserSession();
        await using var second = new BrowserSession();
        await first.StartAsync(executable, profiles.DirectoryFor(profiles.Create("First")), token);
        await second.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Second")), token);
        var tab = await first.OpenAsync(new(fixture.Address, "set"), ViewportWidth, ViewportHeight, token);
        await first.NavigateAsync(tab, new(fixture.Address, "echo"), token);
        await Assert.That(tab.Title).IsEqualTo("cookie-present");
        await Assert.That((await first.CaptureAsync(tab, token)).Length).IsGreaterThan(0);
        await WaitUntilAsync(() => tab.Diagnostics.ConsoleLog.Contains("workspace-console", StringComparison.Ordinal), token);
        await WaitUntilAsync(() => tab.Diagnostics.NetworkLog.Contains("/echo", StringComparison.Ordinal), token);
        await Assert.That(tab.Diagnostics.ConsoleLog).Contains("workspace-console");
        await Assert.That(tab.Diagnostics.NetworkLog).Contains("/echo");

        var other = await second.OpenAsync(new(fixture.Address, "echo"), ViewportWidth, ViewportHeight, token);
        await Assert.That(other.Title).IsEqualTo(CookieAbsentTitle);
        await first.ClearCookiesAsync(token);
        await first.NavigateAsync(tab, new(fixture.Address, "echo"), token);
        await Assert.That(tab.Title).IsEqualTo(CookieAbsentTitle);
        await first.CloseAsync(tab, token);
        await second.CloseAsync(other, token);
    }

    /// <summary>Only the owned profile is locked, and it can be reused and deleted immediately after shutdown.</summary>
    /// <returns>The real browser lifecycle checks.</returns>
    [Test]
    internal async Task ReleasesProfileAfterShutdown()
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test(BrowserRequirement);
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        var profile = profiles.Create("Lifetime");
        var path = profiles.DirectoryFor(profile);
        const int launches = 2;
        for (var index = 0; index < launches; index++)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            await using var session = new BrowserSession();
            await session.StartAsync(executable, path, timeout.Token);
            await Assert.That(() => profiles.Delete(profile)).Throws<IOException>();
            await Assert.That(Directory.Exists(path)).IsTrue();
        }

        profiles.Delete(profile);
        await Assert.That(Directory.Exists(path)).IsFalse();
    }

    /// <summary>A transient file lock delays release and a persistent one remains observable.</summary>
    /// <returns>The profile lock checks.</returns>
    [Test]
    internal async Task WaitsForProfileHandles()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows sharing violations only.");
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        var path = profiles.DirectoryFor(profiles.Create("Pending close"));
        await using var lease = File.Create(Path.Combine(path, ".agentgrid-browser.lock"));
        Task release;
        await using (File.Create(Path.Combine(path, "locked")))
        {
            await Assert.That(() => BrowserProcess.WaitForProfileAsync(lease.Name, TimeSpan.FromMilliseconds(1))).Throws<IOException>();
            release = BrowserProcess.WaitForProfileAsync(lease.Name, TimeSpan.FromSeconds(TimeoutSeconds));
            await Assert.That(release.IsCompleted).IsFalse();
        }

        await release;
    }

    /// <summary>Cross-origin redirects and explicit file navigation cannot escape a tab origin.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task BlocksRedirectsAndFileNavigation()
    {
        var executable = Environment.GetEnvironmentVariable(BrowserVariable);
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test(BrowserRequirement);
            return;
        }

        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        var token = timeout.Token;
        await using var destination = new LoopbackPages();
        await using var fixture = new LoopbackPages(destination.Address);
        await using var browser = new BrowserSession();
        await browser.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Redirect")), token);
        var tab = await browser.OpenAsync(new(fixture.Address, "echo"), ViewportWidth, ViewportHeight, token);
        await Assert.That(() => browser.NavigateAsync(tab, new("file:///private-workspace.html"), token)).Throws<ArgumentException>();
        await Assert.That(() => browser.NavigateAsync(tab, destination.Address, token)).Throws<ArgumentException>();
        await browser.NavigateAsync(tab, new(fixture.Address, "redirect"), token);
        await WaitUntilAsync(() => tab.Blocked, token);
        await Assert.That(tab.Blocked).IsTrue();
        await Assert.That(destination.RequestCount).IsEqualTo(0);
        await browser.CloseAsync(tab, token);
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

    /// <summary>Owns a minimal concurrent loopback HTTP server with synthetic cookie pages.</summary>
    private sealed class LoopbackPages : IAsyncDisposable
    {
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

        /// <summary>Returns a cookie-setting page, cookie echo or cross-origin redirect.</summary>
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

                    var cookie = false;
                    while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } header)
                    {
                        cookie |= header.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)
                            && header.Contains("workspace-fixture=present", StringComparison.Ordinal);
                    }

                    _ = Interlocked.Increment(ref _requestCount);
                    var path = request.Split(' ')[1];
                    var title = cookie ? "cookie-present" : CookieAbsentTitle;
                    var body = $"<!doctype html><title>{title}</title><body>Workspace fixture<script>console.log('workspace-console');</script></body>";
                    var redirect = path == "/redirect" && _redirect is not null;
                    var status = redirect ? "302 Found" : "200 OK";
                    var headers = path == "/set" ? "Set-Cookie: workspace-fixture=present; Path=/; SameSite=Strict\r\n" : string.Empty;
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
