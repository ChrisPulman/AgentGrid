// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services.Generation;

/// <summary>Sends explicitly reviewed, bounded OpenAI-compatible generation requests.</summary>
internal static partial class GenerationTransport
{
    /// <summary>The UTF-8 request and response byte budget.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>The overall send deadline in seconds.</summary>
    private const int TimeoutSeconds = 60;

    /// <summary>The shared client has no ambient credentials, proxy, cookies, or redirect following.</summary>
    private static readonly HttpClient Client = new(
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Validates and freezes the exact request without contacting the destination.</summary>
    /// <param name="target">The selected destination.</param>
    /// <param name="instruction">The selected generation instruction.</param>
    /// <param name="input">The explicitly selected source text.</param>
    /// <returns>The immutable request for review.</returns>
    /// <exception cref="InvalidOperationException">The input or destination is invalid or oversized.</exception>
    internal static GenerationRequest Prepare(GenerationTarget target, string instruction, string input)
    {
        _ = ValidateTarget(target);
        if (string.IsNullOrWhiteSpace(instruction) || string.IsNullOrWhiteSpace(input))
        {
            throw new InvalidOperationException("Select an instruction and source text before reviewing generation.");
        }

        if (instruction.Length > MaximumBytes || input.Length > MaximumBytes)
        {
            throw new InvalidOperationException("The selected generation input exceeds the 1 MiB request limit. Select less text.");
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", target.Model);
            writer.WriteBoolean("stream", false);
            writer.WriteStartArray("messages");
            WriteMessage(writer, "system", instruction);
            WriteMessage(writer, "user", input);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        if (stream.Length > MaximumBytes)
        {
            throw new InvalidOperationException("The selected generation input exceeds the 1 MiB request limit. Select less text.");
        }

        return new(target, Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>Sends precisely the reviewed request and returns assistant text.</summary>
    /// <param name="request">The request approved by the user.</param>
    /// <param name="token">Cancellation for this send.</param>
    /// <returns>The assistant content, without applying it to a workspace.</returns>
    /// <exception cref="InvalidOperationException">The request fails validation or the provider cannot complete it.</exception>
    internal static async Task<string> SendAsync(GenerationRequest request, CancellationToken token)
    {
        var endpoint = ValidateTarget(request.Target);
        if (string.IsNullOrWhiteSpace(request.Json) || Encoding.UTF8.GetByteCount(request.Json) > MaximumBytes)
        {
            throw new InvalidOperationException("Review a generation request within the 1 MiB request limit.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        message.Content = new StringContent(request.Json, Encoding.UTF8, "application/json");
        SetAuthorization(message, request.Target.TokenVariable);
        try
        {
            using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            EnsureSuccess(response.StatusCode);
            var body = await ReadBodyAsync(response.Content, timeout.Token).ConfigureAwait(false);
            return ReadAssistant(body);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("Generation timed out after 60 seconds. Check the provider and retry after review.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Generation could not reach the provider. Check the endpoint and connection, then review again.");
        }
        catch (IOException)
        {
            throw new InvalidOperationException("Generation could not read the provider response. Check the connection and review again.");
        }
    }

    /// <summary>Writes one message using reflection-free JSON APIs.</summary>
    /// <param name="writer">The request writer.</param>
    /// <param name="role">The chat role.</param>
    /// <param name="content">The selected text.</param>
    private static void WriteMessage(Utf8JsonWriter writer, string role, string content)
    {
        writer.WriteStartObject();
        writer.WriteString("role", role);
        writer.WriteString("content", content);
        writer.WriteEndObject();
    }
}
