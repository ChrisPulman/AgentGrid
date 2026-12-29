// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Services.Automation;
using AgentGrid.App.Services.Workflows;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks end-to-end event filtering, durable deduplication and scheduling.</summary>
internal sealed class AutomationDeliveryTests
{
    /// <summary>Fixture credential.</summary>
    private const string Key = "test-only-credential-for-a-private-route";

    /// <summary>Successful check conclusion.</summary>
    private const string Success = "success";

    /// <summary>Retired delivery state.</summary>
    private const string Skipped = "Skipped";

    /// <summary>Expected head commit.</summary>
    private const string Head = "abcdef1234567890abcdef1234567890abcdef12";

    /// <summary>Repository identity.</summary>
    private const string Repo = "sample/client";

    /// <summary>PR event type.</summary>
    private const string Pull = "pull_request";

    /// <summary>Expected action.</summary>
    private const string Opened = "opened";

    /// <summary>Workflow name.</summary>
    private const string Build = "Build";

    /// <summary>Success response.</summary>
    private const int Accepted = (int)HttpStatusCode.Accepted;

    /// <summary>Signed requests must pass the exact check, then run only once across restarts.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task CheckAndReplay()
    {
        using var home = new TestFolder();
        var host = new Host();
        var clock = new ManualTime();
        var router = new AutomationCoordinator(home.Path, host, host, clock);
        router.Create(new(Build, "Review", Pull, string.Empty, string.Empty, Repo, Opened, Build, true, false, Key));
        var route = router.Routes[0].Id;
        const string body = $$$"""
            {"action":"opened","repository":{"full_name":"sample/client"},"number":1,"pull_request":{"number":1,"title":"UNTRUSTED","head":{"sha":"{{{Head}}}"}} }
            """;
        var request = Signed(route, Pull, body);
        await Assert.That(router.Receive(request)).IsEqualTo(Accepted);
        router = new(home.Path, host, host, clock);
        await Assert.That(router.Receive(request)).IsEqualTo((int)HttpStatusCode.Conflict);
        await Assert.That(router.Receive(Signed(route, Pull, body))).IsEqualTo((int)HttpStatusCode.Conflict);
        await Assert.That(router.Receive(Check(route, Head, "failure"))).IsEqualTo(Accepted);
        await Assert.That(router.Receive(Check(route, Head.ToUpperInvariant().Replace('A', 'B'), Success))).IsEqualTo(Accepted);
        await router.TickAsync();
        await Assert.That(host.Starts).IsEmpty();
        await Assert.That(router.Receive(Check(route, Head, Success))).IsEqualTo(Accepted);
        await router.TickAsync();
        await Assert.That(host.Starts).HasSingleItem();
        await Assert.That(host.Starts[0].Prompt).DoesNotContain("UNTRUSTED");
        router = new(home.Path, host, host, clock);
        await router.TickAsync();
        await Assert.That(host.Starts).HasSingleItem();
        router.Enable(route, false);
        await Assert.That(router.Receive(request)).IsEqualTo((int)HttpStatusCode.NotFound);
    }

    /// <summary>A later successful check cannot revive a delivery retired by disabling the route.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DisableAfterFailedCheck()
    {
        using var home = new TestFolder();
        var host = new Host();
        var router = new AutomationCoordinator(home.Path, host, host, new ManualTime());
        router.Create(new(Build, "Review", Pull, string.Empty, string.Empty, Repo, Opened, Build, true, false, Key));
        var route = router.Routes[0].Id;
        const string body = $$$"""
            {"action":"opened","repository":{"full_name":"sample/client"},"number":1,"pull_request":{"number":1,"head":{"sha":"{{{Head}}}"}} }
            """;
        await Assert.That(router.Receive(Signed(route, Pull, body))).IsEqualTo(Accepted);
        await Assert.That(router.Receive(Check(route, Head, "failure"))).IsEqualTo(Accepted);
        router.Enable(route, false);
        router.Enable(route, true);
        await Assert.That(router.Receive(Check(route, Head, Success))).IsEqualTo(Accepted);
        await router.TickAsync();
        await Assert.That(host.Starts).IsEmpty();
        await Assert.That(router.Deliveries[0].Status).IsEqualTo(Skipped);
    }

    /// <summary>Route filters reject wrong repositories and disabled or tampered events.</summary>
    /// <returns>The checks.</returns>
    [Test]
    [NotInParallel(nameof(AutomationListener))]
    internal async Task IssueFilters()
    {
        const string issues = "issues";
        const string body = """{"action":"opened","repository":{"full_name":"sample/client"},"issue":{"number":4}}""";
        using var home = new TestFolder();
        var host = new Host();
        var router = new AutomationCoordinator(home.Path, host, host, new ManualTime());
        router.Create(new("Triage", "Read", issues, string.Empty, string.Empty, Repo, Opened, string.Empty, false, false, Key));
        var route = router.Routes[0].Id;
        var request = Signed(route, issues, body);
        await Assert.That(router.Receive(request with { Body = [1] })).IsEqualTo((int)HttpStatusCode.Unauthorized);
        var other = body.Replace(Repo, "sample/other", StringComparison.Ordinal);
        await Assert.That(router.Receive(Signed(route, issues, other))).IsEqualTo((int)HttpStatusCode.Forbidden);
        await VerifyLoopbackAsync(router, request);
        router.Enable(route, false);
        router.Enable(route, true);
        await router.TickAsync();
        await Assert.That(host.Starts).IsEmpty();
        await Assert.That(router.Deliveries[0].Status).IsEqualTo(Skipped);
    }

    /// <summary>Schedules skip concurrent occurrences and retry only with a fresh precheck.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task OverlapAndRetry()
    {
        using var home = new TestFolder();
        var host = new Host { Refusal = "dirty" };
        var clock = new ManualTime();
        var router = new AutomationCoordinator(home.Path, host, host, clock);
        router.Create(new(Build, "Test", "cron", "* * * * *", "UTC", string.Empty, string.Empty, string.Empty, true, true, string.Empty));
        clock.Advance(TimeSpan.FromMinutes(1));
        await router.TickAsync();
        await Assert.That(host.Starts).IsEmpty();
        var first = router.Deliveries[0];
        await Assert.That(first.Status).IsEqualTo("Blocked");
        host.Refusal = string.Empty;
        router.Retry(first.Id);
        await Assert.That(() => router.Retry(first.Id)).Throws<InvalidOperationException>();
        await router.TickAsync();
        clock.Advance(TimeSpan.FromMinutes(1));
        await router.TickAsync();
        await Assert.That(host.Starts).HasSingleItem();
        await Assert.That(router.Deliveries[^1].Status).IsEqualTo(Skipped);
        host.Phase = RunPhase.Completed;
        await router.TickAsync();
        clock.Advance(TimeSpan.FromMinutes(1));
        await router.TickAsync();
        await Assert.That(host.Previous).IsEqualTo(host.Starts[0].TaskId);
        await Assert.That(host.Starts[^1].TaskId).IsNotEqualTo(host.Previous);
    }

    /// <summary>Delivers real signed bytes through the listener before retrying the same envelope.</summary>
    /// <param name="router">Isolated router.</param>
    /// <param name="request">Signed issue event.</param>
    /// <returns>The HTTP checks.</returns>
    private static async Task VerifyLoopbackAsync(AutomationCoordinator router, HookRequest request)
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        await using var listener = new AutomationListener(port, item => Task.FromResult(router.Receive(item)));
        var endpoint = new Uri($"http://127.0.0.1:{port}/agentgrid/hooks/{request.RouteId:N}");
        using var transport = Client();
        using var first = Envelope(endpoint, request);
        using var accepted = await transport.SendAsync(first);
        await Assert.That(accepted.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        using var second = Envelope(endpoint, request);
        using var replay = await transport.SendAsync(second);
        await Assert.That(replay.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    /// <summary>Shares a single isolated loopback pool between the original and redelivery.</summary>
    /// <returns>Disposable loopback client.</returns>
    private static HttpClient Client() => new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true });

    /// <summary>Builds an independent HTTP request.</summary>
    /// <param name="endpoint">Loopback listener.</param>
    /// <param name="request">Signed event.</param>
    /// <returns>Request for one attempt.</returns>
    private static HttpRequestMessage Envelope(Uri endpoint, HookRequest request)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(request.Body) };
        message.Content.Headers.ContentType = new("application/json");
        message.Headers.Add("X-GitHub-Delivery", request.Delivery);
        message.Headers.Add("X-GitHub-Event", request.Event);
        message.Headers.Add("X-Hub-Signature-256", request.Signature);
        return message;
    }

    /// <summary>Signs a check run for the selected head.</summary>
    /// <param name="route">Receiver.</param>
    /// <param name="head">Commit.</param>
    /// <param name="conclusion">Result.</param>
    /// <returns>Signed envelope.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static HookRequest Check(Guid route, string head, string conclusion) =>
        Signed(route, "check_run", $$$"""
            {"action":"completed","repository":{"full_name":"sample/client"},"check_run":{"name":"Build","status":"completed","head_sha":"{{{head}}}","conclusion":"{{{conclusion}}}"}}
            """);

    /// <summary>Signs the exact test bytes.</summary>
    /// <param name="route">Receiver.</param>
    /// <param name="kind">Event name.</param>
    /// <param name="body">JSON.</param>
    /// <returns>Signed request.</returns>
    private static HookRequest Signed(Guid route, string kind, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData("test-only-credential-for-a-private-route"u8, bytes));
        return new(route, Guid.NewGuid().ToString("D"), kind, $"sha256={signature}", bytes);
    }

    /// <summary>Records child identities and the selected session.</summary>
    private sealed class Host : IWorkflowHost, IAutomationHost
    {
        /// <summary>Gets submitted requests.</summary>
        internal List<TaskRequest> Starts { get; } = [];

        /// <summary>Gets or sets the precheck refusal.</summary>
        internal string Refusal { get; set; } = string.Empty;

        /// <summary>Gets or sets the observed phase.</summary>
        internal RunPhase Phase { get; set; } = RunPhase.Running;

        /// <summary>Gets the previous child.</summary>
        internal Guid Previous { get; private set; }

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public TaskRequest Capture(string prompt) => new(Guid.NewGuid(), prompt, [], [], string.Empty, string.Empty) { Project = new(Guid.NewGuid(), Build, string.Empty, []) };

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public string Validate(TaskRequest template) => string.Empty;

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public Task<string> CheckCleanAsync(TaskRequest request) => Task.FromResult(Refusal);

        /// <inheritdoc/>
        public bool Submit(TaskRequest request, Guid previous)
        {
            Starts.Add(request);
            Previous = previous;
            return true;
        }

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public WorkflowObservation Observe(TaskRequest request) => new(Phase, string.Empty);

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool StartChild(TaskRequest request) => Submit(request, Guid.Empty);

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void CancelChild(TaskRequest request) => Phase = RunPhase.Cancelled;

        /// <inheritdoc/>
        public void OpenChild(Guid taskId)
        {
        }
    }
}
