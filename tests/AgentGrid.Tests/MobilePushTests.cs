// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentGrid.App.Services.Mobile.Push;

namespace AgentGrid.Tests;

/// <summary>Exercises provider authentication and private payloads with isolated HTTP transports.</summary>
internal sealed class MobilePushTests
{
    /// <summary>The sample native token length in hexadecimal characters.</summary>
    private const int AppleTokenLength = 64;

    /// <summary>The generated service account signing key size.</summary>
    private const int RsaKeyBits = 2048;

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
            var result = await sender.SendAsync("ios", new('a', AppleTokenLength), "device-one", taskId, CancellationToken.None);
            await Assert.That(result).IsEqualTo(accepted);
            await Assert.That(handler.Address).IsEqualTo($"https://api.sandbox.push.apple.com/3/device/{new string('a', AppleTokenLength)}");
            using var payload = JsonDocument.Parse(handler.Body);
            await Assert.That(payload.RootElement.GetProperty(nameof(taskId)).GetString()).IsEqualTo(taskId.ToString("D"));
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
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task FirebaseUsesFixedOriginsAndPrivateData()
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
            await Assert.That(await sender.SendAsync("android", "registration-token", "device-two", taskId, CancellationToken.None)).IsTrue();
            await Assert.That(handler.OAuthAddress).IsEqualTo("https://oauth2.googleapis.com/token");
            await Assert.That(handler.Address).IsEqualTo("https://fcm.googleapis.com/v1/projects/test-project/messages:send");
            using var payload = JsonDocument.Parse(handler.Body);
            var message = payload.RootElement.GetProperty("message");
            await Assert.That(message.TryGetProperty("notification", out _)).IsFalse();
            await Assert.That(message.GetProperty("android").GetProperty("priority").GetString()).IsEqualTo("HIGH");
            await Assert.That(message.GetProperty("data").GetProperty(nameof(taskId)).GetString()).IsEqualTo(taskId.ToString("D"));
            await Assert.That(message.GetProperty("data").GetProperty("deviceId").GetString()).IsEqualTo("device-two");
        }
        finally
        {
            File.Delete(path);
        }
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
            await Assert.That(await sender.SendAsync("ios", "../../private-token", "device", Guid.NewGuid(), CancellationToken.None)).IsFalse();
            await Assert.That(handler.Calls).IsEqualTo(0);
            await Assert.That(await sender.SendAsync("ios", new('a', AppleTokenLength), "device", Guid.NewGuid(), CancellationToken.None)).IsFalse();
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
}
