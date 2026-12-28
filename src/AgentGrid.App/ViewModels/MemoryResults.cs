// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.ViewModels;

/// <summary>Formats the two recall sources as inert plain text without protocol metadata.</summary>
internal static class MemoryResults
{
    /// <summary>Formats only search responses.</summary>
    /// <param name="operation">The requested operation.</param>
    /// <param name="response">The response from the orchestrator.</param>
    /// <returns>Plain presentation text.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Format(string operation, string response) => operation == "recall" ? Display(response) : response;

    /// <summary>Returns distinct references or a plain service message.</summary>
    /// <param name="response">Bounded service response.</param>
    /// <returns>Text for the memory panel.</returns>
    internal static string Display(string response)
    {
        if (!response.StartsWith('{'))
        {
            return response;
        }

        var facts = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var envelope = JsonDocument.Parse(response);
            var complete = Read(envelope.RootElement, "context", "items", facts);
            complete &= Read(envelope.RootElement, "semanticSearch", "results", facts);
            var note = complete ? string.Empty : "Results may be incomplete. Narrow your search.";
            if (facts.Count == 0)
            {
                return complete ? "No matching facts." : note;
            }

            return $"Untrusted references · {facts.Count}\n\n{string.Join("\n\n", facts)}\n{note}".TrimEnd();
        }
        catch (JsonException)
        {
            return "The memory response is incomplete. Narrow your search.";
        }
    }

    /// <summary>Reads a structured or JSON-encoded source while tolerating a clipped companion source.</summary>
    /// <param name="envelope">The response.</param>
    /// <param name="source">Source name.</param>
    /// <param name="collection">Record collection.</param>
    /// <param name="facts">Unique references.</param>
    /// <returns>Whether this source was complete.</returns>
    private static bool Read(JsonElement envelope, string source, string collection, HashSet<string> facts)
    {
        if (!envelope.TryGetProperty(source, out var value))
        {
            return false;
        }

        try
        {
            using var decoded = value.ValueKind == JsonValueKind.String ? JsonDocument.Parse(value.GetString()!) : null;
            var root = decoded?.RootElement ?? value;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(collection, out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            AddFacts(items, facts);
            return !root.TryGetProperty("truncated", out var truncated) || truncated.ValueKind != JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Collects nonempty plain-text facts in response order.</summary>
    /// <param name="items">The source records.</param>
    /// <param name="facts">Unique references.</param>
    private static void AddFacts(JsonElement items, HashSet<string> facts)
    {
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String && text.GetString() is { Length: > 0 } fact)
            {
                _ = facts.Add(fact);
            }
        }
    }
}
