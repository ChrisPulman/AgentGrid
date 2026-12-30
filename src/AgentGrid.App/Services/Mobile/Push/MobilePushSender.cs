// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Mobile.Push;

/// <summary>Sends privacy-preserving task alerts directly to Apple and Firebase.</summary>
internal sealed class MobilePushSender : IDisposable
{
    /// <summary>The transport timeout in seconds.</summary>
    private const int TransportSeconds = 15;

    /// <summary>The complete delivery deadline in seconds.</summary>
    private const int DeadlineSeconds = 20;

    /// <summary>The maximum OAuth response size.</summary>
    private const int ResponseLimit = 65_536;

    /// <summary>The number of hex characters per byte.</summary>
    private const int HexPair = 2;

    /// <summary>The owned provider HTTP client.</summary>
    private readonly HttpClient _client;

    /// <summary>The owner configuration.</summary>
    private readonly MobilePushSettings _settings;

    /// <summary>The credential token cache.</summary>
    private readonly MobilePushAuthorization _authorization;

    /// <summary>Initializes a new instance of the <see cref="MobilePushSender"/> class.</summary>
    public MobilePushSender()
        : this(MobilePushSettings.FromEnvironment(), new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MobilePushSender"/> class with local owner settings.</summary>
    /// <param name="settings">The owner configuration.</param>
    internal MobilePushSender(MobilePushSettings settings)
        : this(settings, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MobilePushSender"/> class with an isolated transport.</summary>
    /// <param name="settings">The owner configuration.</param>
    /// <param name="handler">The owned transport; endpoints remain fixed.</param>
    /// <param name="clock">The credential clock, defaulting to the system provider.</param>
    internal MobilePushSender(MobilePushSettings settings, HttpMessageHandler handler, TimeProvider? clock = null)
    {
        _settings = settings;
        _client = new(handler) { Timeout = TimeSpan.FromSeconds(TransportSeconds), MaxResponseContentBufferSize = ResponseLimit };
        _authorization = new(settings, _client, clock ?? TimeProvider.System);
    }

    /// <summary>Gets the immutable owner configuration for retaining Apple settings during Firebase changes.</summary>
    internal MobilePushSettings Settings => _settings;

    /// <summary>Gets the local Apple configuration hint.</summary>
    internal string AppleSetup => _settings.AppleSetup;

    /// <summary>Gets the local Firebase configuration hint.</summary>
    internal string AndroidSetup => _settings.AndroidSetup;

    /// <summary>Disposes owned network and credential resources.</summary>
    public void Dispose()
    {
        _authorization.Dispose();
        _client.Dispose();
    }

    /// <summary>Checks native token syntax before using it in an endpoint or payload.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="value">The token.</param>
    /// <returns>Whether the token is bounded and correctly encoded.</returns>
    internal static bool ValidToken(string platform, string value)
    {
        if (platform is not "ios" and not "android" and not "android-fid")
        {
            return false;
        }

        if (string.IsNullOrEmpty(value) || value.Length > 4096 || (platform == "ios" && (value.Length > 512 || value.Length % HexPair != 0)))
        {
            return false;
        }

        return TokenCharacters(platform == "ios", value);
    }

    /// <summary>Checks whether a platform has configured credentials.</summary>
    /// <param name="platform">The lowercase platform identifier.</param>
    /// <returns>Whether delivery is configured.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Supports(string platform) => _settings.Supports(platform);

    /// <summary>Sends a generic alert without task contents or project information.</summary>
    /// <param name="platform">The lowercase platform identifier.</param>
    /// <param name="pushToken">The current native registration token.</param>
    /// <param name="deviceId">The registered device identifier.</param>
    /// <param name="taskId">The task to open after authenticated navigation.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>Whether the provider accepted the alert.</returns>
    internal async Task<bool> SendAsync(string platform, string pushToken, string deviceId, Guid taskId, CancellationToken token)
    {
        if (!Supports(platform) || !ValidToken(platform, pushToken) || !Secrets.IsDeviceId(deviceId) || taskId == Guid.Empty)
        {
            return false;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(DeadlineSeconds));
        try
        {
            var authorization = await _authorization.GetAsync(platform, deadline.Token).ConfigureAwait(false);
            using var request = CreateRequest(platform, pushToken, deviceId, taskId, authorization);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (ExpectedFailure(exception))
        {
            // Credentials, registration tokens, response bodies and exception messages are never logged.
            return false;
        }
    }

    /// <summary>Creates generic native alerts and bounded navigation data.</summary>
    /// <param name="platform">The registration type reported by the client.</param>
    /// <param name="pushToken">The registration token.</param>
    /// <param name="deviceId">The device identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    /// <returns>The provider payload.</returns>
    private static JsonObject Payload(string platform, string pushToken, string deviceId, Guid taskId)
    {
        var alert = new JsonObject { ["title"] = "AgentGrid", ["body"] = "A task needs your attention." };
        return platform == "ios" ? new JsonObject
            {
                ["aps"] = new JsonObject { [nameof(alert)] = alert, ["sound"] = "default", ["category"] = "AGENTGRID_TASK" },
                [nameof(deviceId)] = deviceId,
                [nameof(taskId)] = taskId.ToString("D"),
            } : new JsonObject
        {
            ["message"] = new JsonObject
            {
                [platform == "android-fid" ? "fid" : "token"] = pushToken,
                ["android"] = new JsonObject { ["priority"] = "HIGH" },
                ["data"] = new JsonObject { [nameof(deviceId)] = deviceId, [nameof(taskId)] = taskId.ToString("D") },
            },
        };
    }

    /// <summary>Checks the permitted character alphabet for native registration tokens.</summary>
    /// <param name="ios">Whether Apple hexadecimal syntax is required.</param>
    /// <param name="value">The bounded token.</param>
    /// <returns>Whether every character is permitted.</returns>
    private static bool TokenCharacters(bool ios, string value)
    {
        foreach (var character in value)
        {
            if (ios ? !char.IsAsciiHexDigit(character) : character is <= ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Classifies malformed credential fields without exposing their contents.</summary>
    /// <param name="exception">The credential failure.</param>
    /// <returns>Whether this is a malformed credential or authorization response.</returns>
    private static bool CredentialFailure(Exception exception) => exception is KeyNotFoundException or FormatException or OverflowException;

    /// <summary>Classifies operational failures without exposing provider diagnostics.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether delivery should report a generic failure.</returns>
    private static bool ExpectedFailure(Exception exception) => exception is HttpRequestException or OperationCanceledException or IOException
        or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException
        or UnauthorizedAccessException || CredentialFailure(exception);

    /// <summary>Creates a fixed-origin provider request.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="pushToken">The native token.</param>
    /// <param name="deviceId">The device identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    /// <param name="authorization">The short-lived bearer credential.</param>
    /// <returns>The owned request.</returns>
    private HttpRequestMessage CreateRequest(string platform, string pushToken, string deviceId, Guid taskId, string authorization)
    {
        var ios = platform == "ios";
        var host = _settings.AppleSandbox ? "api.sandbox.push.apple.com" : "api.push.apple.com";
        var endpoint = ios ? $"https://{host}/3/device/{pushToken}" : _authorization.FirebaseEndpoint;
        var payload = Payload(platform, pushToken, deviceId, taskId);
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        request.Headers.Authorization = new("bearer", authorization);
        if (ios)
        {
            request.Headers.Add("apns-topic", _settings.AppleTopic);
            request.Headers.Add("apns-push-type", "alert");
            request.Headers.Add("apns-priority", "10");
        }

        return request;
    }
}
