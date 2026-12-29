// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentGrid.App.Services.Mobile;
using AgentGrid.App.Services.Mobile.Push;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Mobile;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises provider authentication and private payloads with isolated HTTP transports.</summary>
internal sealed class MobilePushTests
{
    /// <summary>The sample native token length in hexadecimal characters.</summary>
    private const int AppleTokenLength = 64;

    /// <summary>The generated service account signing key size.</summary>
    private const int RsaKeyBits = 2048;

    /// <summary>Confirms setup hints do not expose paths or claim to have validated credentials.</summary>
    /// <returns>The setup checks.</returns>
    [Test]
    internal async Task SetupHints()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "private.json");
        var settings = new MobilePushSettings { GoogleKeyPath = path, AppleKeyPath = path };
        await Assert.That(settings.AndroidSetup).Contains("Set a Firebase");
        await File.WriteAllTextAsync(path, "{}");
        await Assert.That(settings.AndroidSetup).IsEqualTo("Android · Service account file found");
        await Assert.That(settings.AppleSetup).Contains("Check APNs");
        await Assert.That(AppleSettings(path).AppleSetup).IsEqualTo("iOS · Sandbox settings found");
    }

    /// <summary>Slow delivery must not hide a later transition or mask a partial failure.</summary>
    /// <returns>The listener and provider checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SlowDelivery() => HeadlessApp.RunAsync(static async () =>
    {
        const int intervalMilliseconds = 50;
        const int timeoutSeconds = 15;
        using var folder = new TestFolder();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var path = Path.Combine(folder.Path, "apple.p8");
        await File.WriteAllTextAsync(path, key.ExportPkcs8PrivateKeyPem());
        var handler = new SlowHandler();
        var id = Guid.NewGuid();
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var paired = false;
        var baseline = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MobileTask[] Tasks()
        {
            if (handler.Started.Task.IsCompleted)
            {
                _ = observed.TrySetResult();
                return [new(id, "Test", "Done", false, false)];
            }

            _ = baseline.TrySetResult();
            return [new(id, "Test", "Active", true, paired)];
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), Tasks, sender: new(AppleSettings(path), handler))
        {
            PollInterval = TimeSpan.FromMilliseconds(intervalMilliseconds),
        };
        host.Start(IPAddress.Loopback.ToString(), 0);
        foreach (var suffix in "ab")
        {
            var phone = await MobileTransport.PairAsync(host.Offer(false, false, false, true), $"Phone {suffix}", deadline.Token);
            var registration = new MobileRequest("push") { Platform = "ios", PushToken = new(suffix, AppleTokenLength) };
            var reply = await MobileTransport.SendAsync(phone, registration, deadline.Token);
            await Assert.That(reply.Error).IsEmpty();

            // Begin observing with one phone, then add the second while polling is active.
            await baseline.Task.WaitAsync(deadline.Token);
        }

        host.Changed += (_, _) => reported.TrySetResult(host.AlertStatus);
        paired = true;
        await observed.Task.WaitAsync(deadline.Token);
        _ = handler.Release.TrySetResult();
        await Assert.That(await reported.Task.WaitAsync(deadline.Token)).Contains("1 of 2");
        await handler.Finished.Task.WaitAsync(deadline.Token);
    });

    /// <summary>Apple sends generic category alerts and reports provider acceptance.</summary>
    /// <param name="status">The provider result.</param>
    /// <param name="accepted">Whether delivery is accepted.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments(HttpStatusCode.OK, true)]
    [Arguments(HttpStatusCode.Gone, false)]
    internal async Task AppleUsesGenericAuthenticatedAlert(HttpStatusCode status, bool accepted)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(path, key.ExportPkcs8PrivateKeyPem());
            var handler = new PushHandler(status);
            using var sender = new MobilePushSender(AppleSettings(path), handler);
            var taskId = Guid.NewGuid();
            var deviceId = Secrets.DeviceId(Secrets.Hash(Secrets.CreateToken()));
            var result = await sender.SendAsync("ios", new('a', AppleTokenLength), deviceId, taskId, CancellationToken.None);
            await Assert.That(result).IsEqualTo(accepted);
            await Assert.That(handler.Address).IsEqualTo($"https://api.sandbox.push.apple.com/3/device/{new string('a', AppleTokenLength)}");
            using var payload = JsonDocument.Parse(handler.Body);
            await Assert.That(payload.RootElement.GetProperty(nameof(taskId)).GetString()).IsEqualTo(taskId.ToString("D"));
            var device = payload.RootElement.GetProperty(nameof(deviceId)).GetString();
            await Assert.That(device).IsEqualTo(deviceId);
            await Assert.That(PhoneRuntime.TryReadAlert(device, payload.RootElement.GetProperty(nameof(taskId)).GetString(), out var parsed)).IsTrue();
            await Assert.That(parsed).IsEqualTo(taskId);
            var aps = payload.RootElement.GetProperty("aps");
            await Assert.That(aps.GetProperty("category").GetString()).IsEqualTo("AGENTGRID_TASK");
            await Assert.That(aps.GetProperty("alert").GetProperty("body").GetString()).IsEqualTo("A task needs your attention.");
            await Assert.That(handler.HasBearer).IsTrue();
            await Assert.That(handler.Version).IsEqualTo(HttpVersion.Version20);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Google assertions use the fixed OAuth audience and FCM receives only navigation data.</summary>
    /// <param name="platform">Legacy token or installation identifier registration.</param>
    /// <param name="field">The matching Firebase HTTP v1 destination.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("android", "token")]
    [Arguments("android-fid", "fid")]
    internal async Task FirebaseUsesFixedOriginsAndPrivateData(string platform, string field)
    {
        using var key = RSA.Create(RsaKeyBits);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var credential = new JsonObject
            {
                ["type"] = "service_account",
                ["project_id"] = "test-project",
                ["client_email"] = "sender@test-project.iam.gserviceaccount.com",
                ["private_key"] = key.ExportPkcs8PrivateKeyPem(),
                ["token_uri"] = "https://attacker.invalid/steal",
            };
            await File.WriteAllTextAsync(path, credential.ToJsonString());
            var handler = new PushHandler(HttpStatusCode.OK);
            using var sender = new MobilePushSender(new MobilePushSettings { GoogleKeyPath = path }, handler);
            var taskId = Guid.NewGuid();
            var deviceId = Secrets.DeviceId(Secrets.Hash(Secrets.CreateToken()));
            await Assert.That(await sender.SendAsync(platform, "registration-token", deviceId, taskId, CancellationToken.None)).IsTrue();
            await Assert.That(handler.OAuthAddress).IsEqualTo("https://oauth2.googleapis.com/token");
            await Assert.That(handler.Address).IsEqualTo("https://fcm.googleapis.com/v1/projects/test-project/messages:send");
            using var payload = JsonDocument.Parse(handler.Body);
            var message = payload.RootElement.GetProperty("message");
            await Assert.That(message.GetProperty(field).GetString()).IsEqualTo("registration-token");
            await Assert.That(message.TryGetProperty(field == "fid" ? "token" : "fid", out _)).IsFalse();
            await Assert.That(message.TryGetProperty("notification", out _)).IsFalse();
            await Assert.That(message.GetProperty("android").GetProperty("priority").GetString()).IsEqualTo("HIGH");
            await Assert.That(message.GetProperty("data").GetProperty(nameof(taskId)).GetString()).IsEqualTo(taskId.ToString("D"));
            var data = message.GetProperty("data");
            await Assert.That(data.GetProperty(nameof(deviceId)).GetString()).IsEqualTo(deviceId);
            await Assert.That(PhoneRuntime.TryReadAlert(data.GetProperty(nameof(deviceId)).GetString(), data.GetProperty(nameof(taskId)).GetString(), out var parsed)).IsTrue();
            await Assert.That(parsed).IsEqualTo(taskId);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Malformed or swapped notification fields never become task destinations.</summary>
    /// <returns>The rejected notification cases.</returns>
    [Test]
    internal async Task RejectsInvalidDestinations()
    {
        var device = Secrets.DeviceId(Secrets.Hash(Secrets.CreateToken()));
        var task = Guid.NewGuid().ToString("D");
        await Assert.That(PhoneRuntime.TryReadAlert(task, device, out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert(task, task, out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert(null, task, out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert(device[..^1], task, out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert($"{device[..^1]}Z", task, out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert(device, Guid.Empty.ToString("D"), out _)).IsFalse();
        await Assert.That(PhoneRuntime.TryReadAlert(device, null, out _)).IsFalse();
    }

    /// <summary>Provider exception messages remain contained and invalid tokens never enter the transport.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task FailuresDoNotExposeProviderDiagnostics()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(path, key.ExportPkcs8PrivateKeyPem());
            var handler = new PushHandler(HttpStatusCode.OK) { Throw = true };
            using var sender = new MobilePushSender(AppleSettings(path), handler);
            var deviceId = Secrets.DeviceId(Secrets.Hash(Secrets.CreateToken()));
            await Assert.That(await sender.SendAsync("ios", "../../private-token", deviceId, Guid.NewGuid(), CancellationToken.None)).IsFalse();
            await Assert.That(await sender.SendAsync("ios", new('a', AppleTokenLength), "device-one", Guid.NewGuid(), CancellationToken.None)).IsFalse();
            await Assert.That(handler.Calls).IsEqualTo(0);
            await Assert.That(await sender.SendAsync("ios", new('a', AppleTokenLength), deviceId, Guid.NewGuid(), CancellationToken.None)).IsFalse();
            await Assert.That(handler.Calls).IsEqualTo(1);
            await Assert.That(sender.Supports("unknown")).IsFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Creates an isolated Apple configuration.</summary>
    /// <param name="path">The temporary generated signing key path.</param>
    /// <returns>The configuration.</returns>
    private static MobilePushSettings AppleSettings(string path) => new()
    {
        AppleKeyPath = path,
        AppleKeyId = "KEY1234567",
        AppleTeamId = "TEAM123456",
        AppleTopic = "com.agentgrid.tests",
        AppleSandbox = true,
    };

    /// <summary>Simulates only the fixed official provider endpoints.</summary>
    /// <param name="status">The delivery status.</param>
    private sealed class PushHandler(HttpStatusCode status) : HttpMessageHandler
    {
        /// <summary>Gets or sets a value indicating whether delivery fails with sensitive provider text.</summary>
        internal bool Throw { get; init; }

        /// <summary>Gets the delivery address.</summary>
        internal string Address { get; private set; } = string.Empty;

        /// <summary>Gets the OAuth address.</summary>
        internal string OAuthAddress { get; private set; } = string.Empty;

        /// <summary>Gets the sent payload.</summary>
        internal string Body { get; private set; } = string.Empty;

        /// <summary>Gets a value indicating whether authorization was supplied.</summary>
        internal bool HasBearer { get; private set; }

        /// <summary>Gets the request HTTP version.</summary>
        internal Version Version { get; private set; } = HttpVersion.Version11;

        /// <summary>Gets the number of transport calls.</summary>
        internal int Calls { get; private set; }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var address = request.RequestUri ?? throw new InvalidOperationException("Missing endpoint.");
            if (address.Host == "oauth2.googleapis.com" && address.AbsolutePath == "/token")
            {
                OAuthAddress = address.AbsoluteUri;
                return new(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"fake-access-token\",\"expires_in\":3600}") };
            }

            if (address.Host is not "api.sandbox.push.apple.com" and not "fcm.googleapis.com")
            {
                throw new InvalidOperationException("Unexpected provider endpoint.");
            }

            if (Throw)
            {
                throw new HttpRequestException("private-provider-registration-token-do-not-display");
            }

            Address = address.AbsoluteUri;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            HasBearer = request.Headers.Authorization?.Scheme == "bearer";
            Version = request.Version;
            return new(status) { Content = new StringContent("private-provider-response-do-not-display") };
        }
    }

    /// <summary>Delays the first provider response and rejects the first destination.</summary>
    private sealed class SlowHandler : HttpMessageHandler
    {
        /// <summary>Number of requests observed.</summary>
        private int _calls;

        /// <summary>Gets the first request signal.</summary>
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Gets the provider release signal.</summary>
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Gets the signal for two transitions on both phones.</summary>
        internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const int expectedCalls = 4;
            _ = Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            _calls++;
            if (_calls == expectedCalls)
            {
                _ = Finished.TrySetResult();
            }

            return new(_calls == 1 ? HttpStatusCode.Gone : HttpStatusCode.OK);
        }
    }
}
