// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace AgentGrid.App.Services.Dictation;

/// <summary>Sends one explicitly approved recording to an OpenAI-compatible transcription endpoint.</summary>
internal static class RemoteSpeech
{
    /// <summary>The shared transport retains connections without retaining request credentials.</summary>
    private static readonly HttpClient Client =
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Checks configuration without contacting the provider or resolving credentials.</summary>
    /// <param name="endpoint">The complete transcription URL.</param>
    /// <param name="model">The provider's model identifier.</param>
    /// <param name="tokenVariable">An optional dedicated environment variable name.</param>
    /// <returns>An empty string on success, otherwise a safe description.</returns>
    internal static string Validate(string endpoint, string model, string tokenVariable)
    {
        if (!IsEndpoint(endpoint))
        {
            return "Use an HTTPS transcription endpoint, or HTTP with a literal loopback IP address. Omit credentials, query strings and fragments.";
        }

        const int MaximumModelLength = 200;
        if (string.IsNullOrWhiteSpace(model) || model.Length > MaximumModelLength || HasControl(model))
        {
            return "Enter a transcription model identifier of up to 200 characters.";
        }

        return IsVariable(tokenVariable)
            ? string.Empty
            : "Use a dedicated AGENTGRID_TRANSCRIPTION_ environment variable for the transcription token.";
    }

    /// <summary>Transcribes in-memory mono PCM without following redirects.</summary>
    /// <param name="endpoint">The complete transcription URL.</param>
    /// <param name="model">The provider's model identifier.</param>
    /// <param name="tokenVariable">An optional dedicated environment variable name.</param>
    /// <param name="audio">Little-endian 16 kHz, 16-bit mono PCM.</param>
    /// <param name="cancellationToken">Discards the request and its response.</param>
    /// <returns>The editable transcript.</returns>
    /// <exception cref="InvalidOperationException">Configuration, audio or the provider response is invalid.</exception>
    internal static async Task<string> SendAsync(string endpoint, string model, string tokenVariable, byte[] audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var error = Validate(endpoint, model, tokenVariable);
        if (error.Length > 0)
        {
            throw new InvalidOperationException(error);
        }

        const int BytesPerSample = 2;
        if (audio.Length is < BytesPerSample or > VoiceClip.MaximumAudioBytes || audio.Length % BytesPerSample != 0 || !audio.AsSpan().ContainsAnyExcept((byte)0))
        {
            throw new InvalidOperationException("No sound detected or recording exceeds two minutes. Check the microphone and try again.");
        }

        using var request = CreateRequest(endpoint, model, tokenVariable, audio);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        const int TimeoutMinutes = 3;
        timeout.CancelAfter(TimeSpan.FromMinutes(TimeoutMinutes));
        try
        {
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("Transcription provider rejected the request. Check the endpoint, model and token settings.");
            }

            var text = await ReadAsync(response.Content, timeout.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Remote transcription timed out. Try a shorter recording.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException)
        {
            throw new InvalidOperationException("Remote transcription failed. Check the provider settings and try again.");
        }
    }

    /// <summary>Requires an actual numeric loopback address for unencrypted requests.</summary>
    /// <param name="uri">The configured URL.</param>
    /// <returns>Whether HTTP is allowed.</returns>
    private static bool IsLoopbackHttp(Uri uri) => uri.Scheme == Uri.UriSchemeHttp
        && IPAddress.TryParse(uri.DnsSafeHost, out var address) && IPAddress.IsLoopback(address);

    /// <summary>Rejects endpoint metadata that could disclose credentials.</summary>
    /// <param name="endpoint">The configured URL.</param>
    /// <returns>Whether it is safe to upload.</returns>
    private static bool IsEndpoint(string endpoint)
    {
        const int MaximumEndpointLength = 2048;
        if (endpoint.Length > MaximumEndpointLength || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            && (uri.Scheme == Uri.UriSchemeHttps || IsLoopbackHttp(uri));
    }

    /// <summary>Checks dedicated credential variable names without reading them.</summary>
    /// <param name="variable">The name.</param>
    /// <returns>Whether lookup is permitted.</returns>
    private static bool IsVariable(string variable)
    {
        const string Prefix = "AGENTGRID_TRANSCRIPTION_";
        const int MaximumVariableLength = 128;
        if (variable.Length == 0)
        {
            return true;
        }

        if (!variable.StartsWith(Prefix, StringComparison.Ordinal) || variable.Length <= Prefix.Length || variable.Length > MaximumVariableLength)
        {
            return false;
        }

        foreach (var character in variable)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks control characters without allocating an enumerator.</summary>
    /// <param name="value">The configured value.</param>
    /// <returns>Whether a control character occurs.</returns>
    private static bool HasControl(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates the multipart WAV upload and resolves only its dedicated token.</summary>
    /// <param name="endpoint">The validated URL.</param>
    /// <param name="model">The model identifier.</param>
    /// <param name="tokenVariable">The dedicated token variable.</param>
    /// <param name="audio">The PCM samples.</param>
    /// <returns>The owned upload request.</returns>
    /// <exception cref="InvalidOperationException">The token is missing or unsuitable for a header.</exception>
    private static HttpRequestMessage CreateRequest(string endpoint, string model, string tokenVariable, byte[] audio)
    {
        var token = tokenVariable.Length == 0 ? string.Empty : Environment.GetEnvironmentVariable(tokenVariable);
        if (tokenVariable.Length > 0 && !IsToken(token))
        {
            throw new InvalidOperationException("The transcription token environment variable is missing or invalid. Set it and restart AgentGrid.");
        }

        const int HeaderLength = 44;
        var wave = new byte[HeaderLength + audio.Length];
        LocalDictation.Header(audio.Length).CopyTo(wave, 0);
        audio.CopyTo(wave, HeaderLength);
        var file = new ByteArrayContent(wave);
        file.Headers.ContentType = new("audio/wav");
        var content = new MultipartFormDataContent { { new StringContent(model), nameof(model) }, { file, nameof(file), "recording.wav" } };
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new("Bearer", token);
        }

        return request;
    }

    /// <summary>Ensures credentials cannot inject headers.</summary>
    /// <param name="token">The environment value.</param>
    /// <returns>Whether the token is a bounded visible ASCII value.</returns>
    private static bool IsToken(string? token)
    {
        const int MaximumTokenLength = 8192;
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaximumTokenLength)
        {
            return false;
        }

        foreach (var character in token)
        {
            if (character is <= ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Bounds the response before parsing its transcript.</summary>
    /// <param name="content">The response content.</param>
    /// <param name="cancellationToken">Cancels reading.</param>
    /// <returns>The transcript.</returns>
    /// <exception cref="InvalidOperationException">The response exceeds the limit or contains no words.</exception>
    private static async Task<string> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        const int MaximumResponseBytes = 65_536;
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[MaximumResponseBytes + 1];
        var count = 0;
        while (count < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            count += read;
        }

        if (count > MaximumResponseBytes)
        {
            throw new InvalidOperationException("Transcription provider returned an oversized response.");
        }

        const int MaximumDepth = 8;
        using var document = JsonDocument.Parse(buffer.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = MaximumDepth });
        var root = document.RootElement;
        var text = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("text", out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
        return !string.IsNullOrEmpty(text) ? text : throw new InvalidOperationException("No words recognized. Check your microphone and try again.");
    }
}
