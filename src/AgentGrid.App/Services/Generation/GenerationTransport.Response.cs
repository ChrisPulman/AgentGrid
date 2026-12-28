// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Generation;

/// <summary>Reads bounded provider responses without surfacing untrusted error bodies.</summary>
internal static partial class GenerationTransport
{
    /// <summary>The maximum provider JSON nesting depth.</summary>
    private const int MaximumDepth = 32;

    /// <summary>Caps both advertised and streamed response sizes.</summary>
    /// <param name="content">The response content.</param>
    /// <param name="token">The send deadline and caller cancellation.</param>
    /// <returns>The bounded response bytes.</returns>
    /// <exception cref="InvalidOperationException">The response exceeds the byte limit.</exception>
    private static async Task<byte[]> ReadBodyAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaximumBytes)
        {
            throw new InvalidOperationException("The provider response exceeded the 1 MiB limit. Request a smaller result.");
        }

        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0)
            {
                return output.ToArray();
            }

            if (output.Length + count > MaximumBytes)
            {
                throw new InvalidOperationException("The provider response exceeded the 1 MiB limit. Request a smaller result.");
            }

            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
    }

    /// <summary>Extracts assistant text while keeping provider diagnostics private.</summary>
    /// <param name="body">The provider JSON bytes.</param>
    /// <returns>The assistant content.</returns>
    /// <exception cref="InvalidOperationException">The response is invalid or contains no assistant text.</exception>
    private static string ReadAssistant(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = MaximumDepth });
            var text = ReadChoice(document.RootElement);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("The provider returned invalid JSON. Check that the endpoint supports chat completions.");
        }

        throw new InvalidOperationException("The provider returned no assistant text. Check that the model supports chat completions.");
    }

    /// <summary>Reads the first nonstreaming choice without reflection.</summary>
    /// <param name="root">The response root.</param>
    /// <returns>The first assistant content, when present.</returns>
    private static string? ReadChoice(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var choice = choices[0];
        return choice.ValueKind == JsonValueKind.Object && choice.TryGetProperty("message", out var message) ? ReadContent(message) : null;
    }

    /// <summary>Reads only text content from a provider message.</summary>
    /// <param name="message">The response message.</param>
    /// <returns>Text content, when present.</returns>
    private static string? ReadContent(JsonElement message) =>
        message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out var content)
        && content.ValueKind == JsonValueKind.String ? content.GetString() : null;
}
