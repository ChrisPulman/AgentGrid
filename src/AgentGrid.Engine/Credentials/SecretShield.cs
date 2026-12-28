// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.Credentials;

/// <summary>Injects resolved credentials and removes their values from provider output.</summary>
/// <param name="values">Environment names and resolved values.</param>
internal sealed class SecretShield(IReadOnlyDictionary<string, string> values)
{
    /// <summary>The replacement for a resolved credential.</summary>
    private const string Redacted = "[REDACTED]";

    /// <summary>The quote bytes surrounding a JSON string.</summary>
    private const int QuoteCount = 2;

    /// <summary>The isolated environment values.</summary>
    private readonly Dictionary<string, string> _values = new(values, StringComparer.Ordinal);

    /// <summary>The distinct nonempty values, longest first.</summary>
    private readonly List<string> _secrets = Order(values);

    /// <summary>Removes actual credential values from text.</summary>
    /// <param name="text">The output.</param>
    /// <returns>The redacted output.</returns>
    internal string Scrub(string text)
    {
        foreach (var value in _secrets)
        {
            text = text.Replace(value, Redacted, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>Checks text for an actual credential value.</summary>
    /// <param name="text">The output.</param>
    /// <returns>Whether a resolved credential occurs.</returns>
    internal bool Contains(string text)
    {
        foreach (var value in _secrets)
        {
            if (text.Contains(value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Sets resolved credentials only in the child environment.</summary>
    /// <param name="info">The child start information.</param>
    internal void Apply(ProcessStartInfo info)
    {
        foreach (var (name, value) in _values)
        {
            info.Environment[name] = value;
        }
    }

    /// <summary>Redacts decoded JSON strings while retaining the surrounding message text.</summary>
    /// <param name="message">A complete output message.</param>
    /// <returns>The safe message.</returns>
    internal string ScrubMessage(string message)
    {
        try
        {
            return ScrubJson(message);
        }
        catch (JsonException)
        {
            return Scrub(message);
        }
    }

    /// <summary>Collects nonempty values in replacement order.</summary>
    /// <param name="values">The resolved values.</param>
    /// <returns>The ordered values.</returns>
    private static List<string> Order(IReadOnlyDictionary<string, string> values)
    {
        var result = new List<string>();
        foreach (var value in values.Values)
        {
            if (value.Length > 0 && !result.Contains(value))
            {
                result.Add(value);
            }
        }

        result.Sort(static (left, right) => right.Length.CompareTo(left.Length));
        return result;
    }

    /// <summary>Replaces string tokens after decoding any JSON escape sequences.</summary>
    /// <param name="message">The JSON message.</param>
    /// <returns>The safe message.</returns>
    private string ScrubJson(string message)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        var reader = new Utf8JsonReader(bytes);
        using var output = new MemoryStream();
        var copied = 0;
        while (reader.Read())
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName))
            {
                continue;
            }

            var text = reader.GetString()!;
            if (!Contains(text))
            {
                continue;
            }

            var start = checked((int)reader.TokenStartIndex);
            output.Write(bytes.AsSpan(copied, start - copied));
            output.WriteByte((byte)'"');
            output.Write(JsonEncodedText.Encode(Scrub(text)).EncodedUtf8Bytes);
            output.WriteByte((byte)'"');
            copied = start + reader.ValueSpan.Length + QuoteCount;
        }

        output.Write(bytes.AsSpan(copied));
        return Scrub(Encoding.UTF8.GetString(output.GetBuffer(), 0, checked((int)output.Length)));
    }
}
