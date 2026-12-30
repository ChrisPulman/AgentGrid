// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Mobile.Push;

/// <summary>Uses the platform cryptography libraries for APNs and Google service-account authentication.</summary>
/// <param name="settings">The owner configuration.</param>
/// <param name="client">The fixed-origin client.</param>
/// <param name="clock">The credential clock.</param>
internal sealed class MobilePushAuthorization(MobilePushSettings settings, HttpClient client, TimeProvider clock) : IDisposable
{
    /// <summary>The fixed Google OAuth token audience and endpoint.</summary>
    private const string GoogleAudience = "https://oauth2.googleapis.com/token";

    /// <summary>The required Apple key size.</summary>
    private const int AppleKeyBits = 256;

    /// <summary>The Apple cache duration in minutes.</summary>
    private const int AppleCacheMinutes = 40;

    /// <summary>The Google assertion lifetime in seconds.</summary>
    private const int GoogleLifetimeSeconds = 3600;

    /// <summary>The minimum Google response lifetime in seconds.</summary>
    private const int GoogleMinimumSeconds = 60;

    /// <summary>The access-token refresh margin in seconds.</summary>
    private const int RefreshMarginSeconds = 30;

    /// <summary>The minimum RSA signing key size.</summary>
    private const int RsaMinimumBits = 2048;

    /// <summary>The maximum project identifier length.</summary>
    private const int ProjectLimit = 128;

    /// <summary>Serializes credential refreshes.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The cached Apple provider token.</summary>
    private string _appleToken = string.Empty;

    /// <summary>The Apple token refresh time.</summary>
    private DateTimeOffset _appleRefresh;

    /// <summary>The cached Google access token.</summary>
    private string _googleToken = string.Empty;

    /// <summary>The Google token refresh time.</summary>
    private DateTimeOffset _googleRefresh;

    /// <summary>Gets the validated fixed-origin Firebase send endpoint.</summary>
    internal string FirebaseEndpoint { get; private set; } = string.Empty;

    /// <summary>Disposes synchronization resources.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _gate.Dispose();

    /// <summary>Validates a selected local service account without contacting Google.</summary>
    /// <param name="path">The owner-selected credential path.</param>
    /// <exception cref="InvalidDataException">The file is not a usable Firebase service account.</exception>
    internal static void ValidateGoogleCredential(string path)
    {
        using var credential = JsonDocument.Parse(MobilePushSettings.ReadCredential(path));
        var root = credential.RootElement;
        if (MobilePushSettings.Required(root, "type") != "service_account"
            || !System.Net.Mail.MailAddress.TryCreate(MobilePushSettings.Required(root, "client_email"), out _))
        {
            throw new InvalidDataException("Select a Firebase service-account JSON file.");
        }

        ValidateProject(MobilePushSettings.Required(root, "project_id"));
        _ = GoogleAssertion(root, TimeProvider.System.GetUtcNow().ToUnixTimeSeconds());
    }

    /// <summary>Gets a cached or refreshed credential.</summary>
    /// <param name="platform">The target platform.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The bearer credential.</returns>
    internal async Task<string> GetAsync(string platform, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (platform == "ios")
            {
                return AppleToken();
            }

            if (clock.GetUtcNow() >= _googleRefresh)
            {
                await RefreshGoogleAsync(token).ConfigureAwait(false);
            }

            return _googleToken;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Signs the official Google service-account OAuth assertion.</summary>
    /// <param name="root">The service-account object.</param>
    /// <param name="now">The issue time in Unix seconds.</param>
    /// <returns>The signed assertion.</returns>
    /// <exception cref="InvalidDataException">The signing key is invalid.</exception>
    private static string GoogleAssertion(JsonElement root, long now)
    {
        var header = new JsonObject { ["alg"] = "RS256", ["typ"] = "JWT" };
        var claims = new JsonObject
        {
            ["iss"] = MobilePushSettings.Required(root, "client_email"),
            ["scope"] = "https://www.googleapis.com/auth/firebase.messaging",
            ["aud"] = GoogleAudience,
            ["iat"] = now,
            ["exp"] = now + GoogleLifetimeSeconds,
        };
        using var key = RSA.Create();
        key.ImportFromPem(MobilePushSettings.Required(root, "private_key"));
        if (key.KeySize < RsaMinimumBits)
        {
            throw new InvalidDataException("Push signing key is invalid.");
        }

        var input = SigningInput(header, claims);
        return $"{input}.{Encode(key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))}";
    }

    /// <summary>Rejects path separators and other non-project characters.</summary>
    /// <param name="project">The Firebase project identifier.</param>
    /// <exception cref="InvalidDataException">The project identifier is invalid.</exception>
    private static void ValidateProject(string project)
    {
        if (project.Length is < 1 or > ProjectLimit)
        {
            throw new InvalidDataException("Push project configuration is invalid.");
        }

        foreach (var character in project)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                throw new InvalidDataException("Push project configuration is invalid.");
            }
        }
    }

    /// <summary>Builds the JWT signing input without reflection-based serialization.</summary>
    /// <param name="header">The JWT header.</param>
    /// <param name="claims">The JWT claims.</param>
    /// <returns>The ASCII signing input.</returns>
    private static string SigningInput(JsonObject header, JsonObject claims) =>
        $"{Encode(Encoding.UTF8.GetBytes(header.ToJsonString()))}.{Encode(Encoding.UTF8.GetBytes(claims.ToJsonString()))}";

    /// <summary>Encodes JWT segments using unpadded base64url.</summary>
    /// <param name="bytes">The segment bytes.</param>
    /// <returns>The encoded segment.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Signs and caches an ES256 Apple provider token for forty minutes.</summary>
    /// <returns>The provider token.</returns>
    /// <exception cref="InvalidDataException">The signing key is invalid.</exception>
    private string AppleToken()
    {
        var now = clock.GetUtcNow();
        if (now < _appleRefresh)
        {
            return _appleToken;
        }

        using var key = ECDsa.Create();
        key.ImportFromPem(MobilePushSettings.ReadCredential(settings.AppleKeyPath));
        if (key.KeySize != AppleKeyBits)
        {
            throw new InvalidDataException("Push signing key is invalid.");
        }

        var header = new JsonObject { ["alg"] = "ES256", ["kid"] = settings.AppleKeyId };
        var claims = new JsonObject { ["iss"] = settings.AppleTeamId, ["iat"] = now.ToUnixTimeSeconds() };
        var input = SigningInput(header, claims);
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        _appleToken = $"{input}.{Encode(signature)}";
        _appleRefresh = now.AddMinutes(AppleCacheMinutes);
        return _appleToken;
    }

    /// <summary>Exchanges an RS256 service-account assertion for a short-lived Google access token.</summary>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The refresh operation.</returns>
    /// <exception cref="InvalidDataException">The credential or authorization response is invalid.</exception>
    private async Task RefreshGoogleAsync(CancellationToken token)
    {
        using var credential = JsonDocument.Parse(MobilePushSettings.ReadCredential(settings.GoogleKeyPath));
        var root = credential.RootElement;
        if (MobilePushSettings.Required(root, "type") != "service_account")
        {
            throw new InvalidDataException("Push credential configuration is invalid.");
        }

        var project = MobilePushSettings.Required(root, "project_id");
        ValidateProject(project);
        var assertion = GoogleAssertion(root, clock.GetUtcNow().ToUnixTimeSeconds());
        using var request = new HttpRequestMessage(HttpMethod.Post, GoogleAudience)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal) { ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = assertion }),
        };
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        var accessToken = MobilePushSettings.Required(result.RootElement, "access_token");
        var seconds = result.RootElement.GetProperty("expires_in").GetInt32();
        if (seconds is < GoogleMinimumSeconds or > GoogleLifetimeSeconds || accessToken.Contains('\r') || accessToken.Contains('\n'))
        {
            throw new InvalidDataException("Push authorization response is invalid.");
        }

        _googleToken = accessToken;
        _googleRefresh = clock.GetUtcNow().AddSeconds(seconds - RefreshMarginSeconds);
        FirebaseEndpoint = $"https://fcm.googleapis.com/v1/projects/{project}/messages:send";
    }
}
