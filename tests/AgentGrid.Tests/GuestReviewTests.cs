// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the isolated guest HTTP surface and explicit desktop moderation.</summary>
[NotInParallel]
internal sealed class GuestReviewTests
{
    /// <summary>The guest message field.</summary>
    private const string MessageField = "message";

    /// <summary>The guest attachment filename field.</summary>
    private const string FileNameField = "filename";

    /// <summary>The guest attachment bytes field.</summary>
    private const string ContentField = "content";

    /// <summary>One character above the accepted message limit.</summary>
    private const int OversizedMessageLength = 4001;

    /// <summary>One byte above the accepted attachment limit.</summary>
    private const int OversizedFileLength = 262_145;

    /// <summary>The invitation lifetime.</summary>
    private static readonly TimeSpan _grantLifetime = TimeSpan.FromMinutes(30);

    /// <summary>The isolated loopback request deadline.</summary>
    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Revoking a link interrupts a pending upload before a provider order can be committed.</summary>
    /// <returns>The pending moderation operation.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelsOutstandingDelivery() => HeadlessApp.RunAsync(static async () =>
    {
        var thread = CreateThread("Cancel the pending guest delivery");
        var committed = false;
        await using var model = new GuestReviewViewModel(
            () => thread,
            static _ => true,
            async (_, _, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                committed = true;
                return true;
            }) { Origin = Origin() };
        Start(model);
        using var http = Client(model);
        var fields = await FieldsAsync(http, model);
        fields[MessageField] = "Inspect before forwarding";
        using var submitted = await PostAsync(http, model, fields);
        await Assert.That(submitted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var accepting = model.AcceptAsync();
        await Assert.That(model.Busy).IsTrue();
        await model.RevokeAsync();
        await accepting.WaitAsync(Wait.Patience);
        await Assert.That(committed).IsFalse();
        await Assert.That(model.Pending.Count).IsEqualTo(0);
        await Assert.That(model.IsSharing).IsFalse();
        await Assert.That(model.Busy).IsFalse();
    });

    /// <summary>Consent is explicit and a shared capture stays bound to its original conversation.</summary>
    /// <returns>The headless HTTP test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FreezesOnlyTheConsentedConversation() => HeadlessApp.RunAsync(static async () =>
    {
        var captured = CreateThread("<script>Shared history</script>");
        var unrelated = CreateThread("Unrelated private history");
        var selected = captured;
        await using var model = CreateModel(() => selected);
        model.Capture();
        await Assert.That(model.Preview).Contains("Shared history");
        model.Share();
        await Assert.That(model.IsSharing).IsFalse();
        await Assert.That(model.Link).IsEmpty();
        model.Consents = true;
        model.Share();
        await Assert.That(model.IsSharing).IsTrue();
        using var http = Client(model);
        captured.Apply(new(captured.HostId, FeedKind.Answer, new(captured.TaskId, 0), 0, new("Future private answer"), null));
        selected = unrelated;
        model.Refresh();
        var markup = await http.GetStringAsync(new Uri($"{model.Origin}/state"));
        await Assert.That(markup).Contains("&lt;script&gt;Shared history&lt;/script&gt;");
        await Assert.That(markup.Contains("<script>Shared history", StringComparison.Ordinal)).IsFalse();
        await Assert.That(markup.Contains("Unrelated private history", StringComparison.Ordinal)).IsFalse();
        await Assert.That(markup.Contains("Future private answer", StringComparison.Ordinal)).IsFalse();
        await Assert.That(markup.Contains(unrelated.TaskId.ToString(), StringComparison.Ordinal)).IsFalse();
    });

    /// <summary>Removing a captured conversation withdraws the invitation and discards unaccepted replies.</summary>
    /// <returns>The orphaned invitation test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DiscardsPendingRepliesWhenConversationIsRemoved() => HeadlessApp.RunAsync(static async () =>
    {
        var thread = CreateThread("Retained guest conversation");
        var retained = true;
        var deliveries = 0;
        await using var model = new GuestReviewViewModel(() => thread, _ => retained, (_, _, _) =>
        {
            deliveries++;
            return Task.FromResult(true);
        }) { Origin = Origin() };
        Start(model);
        using var http = Client(model);
        var fields = await FieldsAsync(http, model);
        fields[MessageField] = "Never deliver after removal";
        using var response = await PostAsync(http, model, fields);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(model.Pending.Count).IsEqualTo(1);
        retained = false;
        await model.AcceptAsync();
        await Assert.That(deliveries).IsEqualTo(0);
        await Assert.That(model.Pending.Count).IsEqualTo(0);
        await Assert.That(model.IsSharing).IsFalse();
        await Assert.That(model.Link).IsEmpty();
    });

    /// <summary>A guest file stays pending until the owner accepts it into the captured conversation.</summary>
    /// <returns>The moderation test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ModeratesRepliesAndPreservesFileBytes() => HeadlessApp.RunAsync(static async () =>
    {
        var captured = CreateThread("Review this conversation");
        var selected = captured;
        ThreadViewModel? deliveredThread = null;
        GuestReply? deliveredReply = null;
        var deliveries = 0;
        await using var model = new GuestReviewViewModel(
            () => selected,
            thread => ReferenceEquals(thread, captured),
            (thread, reply, _) =>
            {
                deliveries++;
                deliveredThread = thread;
                deliveredReply = reply;
                return Task.FromResult(true);
            }) { Origin = Origin() };
        model.Capture();
        model.Consents = true;
        model.Share();
        using var http = Client(model);
        var fields = await FieldsAsync(http, model);
        byte[] bytes = [0, 1, 127, 128, 255];
        fields[MessageField] = "Please review my attachment";
        fields[FileNameField] = "notes.bin";
        fields[ContentField] = Convert.ToBase64String(bytes);
        using var submitted = await PostAsync(http, model, fields);
        await Assert.That(submitted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(deliveries).IsEqualTo(0);
        await Assert.That(model.Pending.Count).IsEqualTo(1);
        using var replayed = await PostAsync(http, model, fields);
        await Assert.That(replayed.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(model.Pending.Count).IsEqualTo(1);
        selected = CreateThread("Another conversation");
        model.Selected = model.Pending[0];
        await model.AcceptAsync();
        await Assert.That(deliveries).IsEqualTo(1);
        await Assert.That(ReferenceEquals(deliveredThread, captured)).IsTrue();
        await Assert.That(deliveredReply!.Message).IsEqualTo("Please review my attachment");
        await Assert.That(deliveredReply.FileName).IsEqualTo("notes.bin");
        await Assert.That(deliveredReply.Content.SequenceEqual(bytes)).IsTrue();
        await Assert.That(model.Pending.Count).IsEqualTo(0);
        await model.AcceptAsync();
        await Assert.That(deliveries).IsEqualTo(1);
        fields = await FieldsAsync(http, model);
        fields[MessageField] = "Reject this reply";
        using var rejected = await PostAsync(http, model, fields);
        await Assert.That(rejected.StatusCode).IsEqualTo(HttpStatusCode.OK);
        model.Selected = model.Pending[0];
        model.Reject();
        await Assert.That(model.Pending.Count).IsEqualTo(0);
        await Assert.That(deliveries).IsEqualTo(1);
    });

    /// <summary>Guest requests cannot invoke task controls, redirect delivery, escape filenames or exceed bounds.</summary>
    /// <param name="field">The crafted field.</param>
    /// <param name="value">The invalid value.</param>
    /// <returns>The boundary test.</returns>
    [Test]
    [Arguments("action", "stop")]
    [Arguments("task", "another-task")]
    [Arguments(FileNameField, "../private.txt")]
    [Arguments(FileNameField, "C:\\private.txt")]
    [Arguments(ContentField, "not-base64!")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsCraftedGuestFields(string field, string value) => HeadlessApp.RunAsync(async () =>
    {
        var thread = CreateThread("Guest boundary");
        await using var model = CreateModel(() => thread);
        Start(model);
        using var http = Client(model);
        var fields = await FieldsAsync(http, model);
        fields[MessageField] = "Guest reply";
        fields[field] = value;
        using var response = await PostAsync(http, model, fields);
        await Assert.That(response.Headers.ConnectionClose).IsTrue();
        await Assert.That(response.StatusCode).IsEqualTo(System.Net.HttpStatusCode.Conflict);
        await Assert.That(model.Pending.Count).IsEqualTo(0);
    });

    /// <summary>Both text and decoded file payloads have hard submission limits.</summary>
    /// <param name="file">Whether to exceed the file limit instead of the text limit.</param>
    /// <returns>The payload test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsOversizedSubmissions(bool file) => HeadlessApp.RunAsync(async () =>
    {
        var thread = CreateThread("Bounded guest reply");
        await using var model = CreateModel(() => thread);
        Start(model);
        using var http = Client(model);
        var fields = await FieldsAsync(http, model);
        fields[MessageField] = file ? "File" : new('x', OversizedMessageLength);
        if (file)
        {
            fields[FileNameField] = "large.bin";
            fields[ContentField] = Convert.ToBase64String(new byte[OversizedFileLength]);
        }

        using var response = await PostAsync(http, model, fields);
        await Assert.That(response.IsSuccessStatusCode).IsFalse();
        await Assert.That(model.Pending.Count).IsEqualTo(0);
    });

    /// <summary>Raw credentials, exact origins, expiration and revocation protect the guest listener.</summary>
    /// <returns>The listener test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnforcesCredentialsOriginsAndExpiry() => HeadlessApp.RunAsync(static async () =>
    {
        var thread = CreateThread("Private guest history");
        var clock = new ManualTime();
        await using var model = new GuestReviewViewModel(() => thread, static _ => true, static (_, _, _) => Task.FromResult(true), clock) { Origin = Origin() };
        Start(model);
        using var http = Client(model);
        using var anonymousRequest = new HttpRequestMessage(HttpMethod.Get, new Uri($"{model.Origin}/state"));
        anonymousRequest.Headers.Add(nameof(HttpRequestHeader.Authorization), "invalid");
        using var anonymous = await http.SendAsync(anonymousRequest);
        await Assert.That(anonymous.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        var fields = await FieldsAsync(http, model);
        fields[MessageField] = "Cross origin";
        _ = http.DefaultRequestHeaders.Remove(nameof(Origin));
        http.DefaultRequestHeaders.Add(nameof(Origin), "https://untrusted.example");
        using var crossOrigin = await PostAsync(http, model, fields);
        await Assert.That(crossOrigin.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        _ = http.DefaultRequestHeaders.Remove(nameof(Origin));
        http.DefaultRequestHeaders.Add(nameof(Origin), model.Origin);
        clock.Advance(TimeSpan.FromMinutes(1));
        using var stale = await PostAsync(http, model, fields);
        await Assert.That(stale.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        fields = await FieldsAsync(http, model);
        fields[MessageField] = "Pending before expiry";
        using var pending = await PostAsync(http, model, fields);
        await Assert.That(pending.StatusCode).IsEqualTo(HttpStatusCode.OK);
        clock.Advance(_grantLifetime);
        using var expired = await http.GetAsync(new Uri($"{model.Origin}/state"));
        await Assert.That(expired.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        model.Refresh();
        await Assert.That(model.Pending.Count).IsEqualTo(0);
        await model.RevokeAsync();
        await Assert.That(model.IsSharing).IsFalse();
        await Assert.That(model.Link).IsEmpty();
        using var probe = new TcpClient();
        var port = new Uri(model.Origin).Port;
        var failure = await Assert.That(() => probe.ConnectAsync(IPAddress.Loopback, port)).Throws<SocketException>();
        await Assert.That(failure!.SocketErrorCode).IsEqualTo(SocketError.ConnectionRefused);
    });

    /// <summary>Creates an isolated actual conversation.</summary>
    /// <param name="prompt">The task prompt.</param>
    /// <returns>The conversation.</returns>
    private static ThreadViewModel CreateThread(string prompt) => new(new(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, prompt), Guid.NewGuid(), static (_, _) => { }, new NoQueues());

    /// <summary>Creates a read capture whose delivery callback never starts a provider.</summary>
    /// <param name="selected">The current selection.</param>
    /// <returns>The isolated sharing controller.</returns>
    private static GuestReviewViewModel CreateModel(Func<ThreadViewModel?> selected) => new(selected, static _ => true, static (_, _, _) => Task.FromResult(true)) { Origin = Origin() };

    /// <summary>Captures and explicitly consents to the selected conversation.</summary>
    /// <param name="model">The sharing controller.</param>
    private static void Start(GuestReviewViewModel model)
    {
        model.Capture();
        model.Consents = true;
        model.Share();
    }

    /// <summary>Creates a dedicated credentialed connection pool.</summary>
    /// <param name="model">The current share.</param>
    /// <returns>The caller-owned transport.</returns>
    private static HttpClient Client(GuestReviewViewModel model)
    {
        var http = new HttpClient(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = _requestTimeout };
        http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), new Uri(model.Link).Fragment[1..]);
        http.DefaultRequestHeaders.Add(nameof(Origin), model.Origin);
        return http;
    }

    /// <summary>Reads the current one-use ticket and prepares exactly the supported reply fields.</summary>
    /// <param name="http">The transport.</param>
    /// <param name="model">The share.</param>
    /// <returns>The editable fields.</returns>
    private static async Task<Dictionary<string, string>> FieldsAsync(HttpClient http, GuestReviewViewModel model)
    {
        var html = await http.GetStringAsync(new Uri($"{model.Origin}/state"));
        const string Prefix = "name=\"ticket\" value=\"";
        var start = html.IndexOf(Prefix, StringComparison.Ordinal) + Prefix.Length;
        return new() { ["ticket"] = html[start..html.IndexOf('"', start)], [MessageField] = string.Empty, [FileNameField] = string.Empty, [ContentField] = string.Empty };
    }

    /// <summary>Posts an actual browser form.</summary>
    /// <param name="http">The transport.</param>
    /// <param name="model">The share.</param>
    /// <param name="fields">The browser form.</param>
    /// <returns>The caller-owned response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<HttpResponseMessage> PostAsync(HttpClient http, GuestReviewViewModel model, Dictionary<string, string> fields) =>
        http.PostAsync(new Uri($"{model.Origin}/action"), new FormUrlEncodedContent(fields));

    /// <summary>Finds an isolated loopback endpoint.</summary>
    /// <returns>The browser origin.</returns>
    private static string Origin()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    }
}
