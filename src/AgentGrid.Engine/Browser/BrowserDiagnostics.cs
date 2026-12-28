// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentGrid.Engine.Browser;

/// <summary>Retains bounded, sanitized diagnostics for the developer console.</summary>
internal sealed partial class BrowserDiagnostics
{
    /// <summary>The retained line count per buffer.</summary>
    private const int MaximumLines = 200;

    /// <summary>The retained character count per line.</summary>
    private const int MaximumLineLength = 512;

    /// <summary>The maximum console arguments retained per event.</summary>
    private const int MaximumArguments = 8;

    /// <summary>Protects both buffers.</summary>
    private readonly Lock _gate = new();

    /// <summary>Stores sanitized console lines.</summary>
    private readonly Queue<string> _console = new();

    /// <summary>Stores sanitized network lines.</summary>
    private readonly Queue<string> _network = new();

    /// <summary>Gets a snapshot of console diagnostics.</summary>
    public string ConsoleLog
    {
        get
        {
            lock (_gate)
            {
                return string.Join('\n', _console);
            }
        }
    }

    /// <summary>Gets a snapshot of network diagnostics.</summary>
    public string NetworkLog
    {
        get
        {
            lock (_gate)
            {
                return string.Join('\n', _network);
            }
        }
    }

    /// <summary>Observes selected CDP events without retaining their original payload.</summary>
    /// <param name="eventName">The CDP event name.</param>
    /// <param name="data">The event parameters.</param>
    internal void Observe(string eventName, JsonElement data)
    {
        switch (eventName)
        {
            case "Runtime.consoleAPICalled":
            {
                Append(_console, $"console {ConsoleValues(data)}");
                break;
            }

            case "Runtime.exceptionThrown":
            {
                Append(_console, $"exception {Sanitize(Text(Property(data, "exceptionDetails"), "text"))}");
                break;
            }

            case "Network.requestWillBeSent":
            {
                var request = Property(data, "request");
                Append(_network, $"request {Sanitize(Text(request, "method"))} {Address(Text(request, "url"))}");
                break;
            }

            case "Network.responseReceived":
            {
                var response = Property(data, "response");
                var status = Property(response, "status");
                Append(_network, $"response {(status.ValueKind == JsonValueKind.Number ? status.GetRawText() : "?")} {Address(Text(response, "url"))}");
                break;
            }

            case "Network.loadingFailed":
            {
                Append(_network, "request failed");
                break;
            }
        }
    }

    /// <summary>Clears both diagnostic buffers atomically.</summary>
    internal void Clear()
    {
        lock (_gate)
        {
            _console.Clear();
            _network.Clear();
        }
    }

    /// <summary>Formats a bounded set of primitive console arguments.</summary>
    /// <param name="data">The event parameters.</param>
    /// <returns>The sanitized console arguments.</returns>
    private static string ConsoleValues(JsonElement data)
    {
        var values = new List<string>();
        if (Property(data, "args") is { ValueKind: JsonValueKind.Array } arguments)
        {
            foreach (var argument in arguments.EnumerateArray())
            {
                if (values.Count == MaximumArguments)
                {
                    break;
                }

                var value = Property(argument, "value");
                values.Add(value.ValueKind switch
                {
                    JsonValueKind.String => Sanitize(value.GetString() ?? string.Empty),
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => Sanitize(value.GetRawText()),
                    _ => "[object]",
                });
            }
        }

        return string.Join(' ', values);
    }

    /// <summary>Reads a property from an optional object.</summary>
    /// <param name="value">The optional parent object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The property or an undefined element.</returns>
    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    /// <summary>Reads an optional string property.</summary>
    /// <param name="value">The optional parent object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The string or an empty value.</returns>
    private static string Text(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() ?? string.Empty : string.Empty;

    /// <summary>Formats only the public origin and path of HTTP addresses.</summary>
    /// <param name="value">The original address.</param>
    /// <returns>A stripped address or omission marker.</returns>
    private static string Address(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? PublicAddress(uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped))
            : "[address omitted]";

    /// <summary>Bounds an already stripped public address.</summary>
    /// <param name="value">The public address.</param>
    /// <returns>A bounded address or redaction marker.</returns>
    private static string PublicAddress(string value) => SensitivePattern().IsMatch(value)
        ? "[redacted]"
        : value[..Math.Min(value.Length, MaximumLineLength)];

    /// <summary>Removes sensitive messages, embedded addresses and control characters.</summary>
    /// <param name="value">The primitive text.</param>
    /// <returns>The sanitized text.</returns>
    private static string Sanitize(string value)
    {
        if (SensitivePattern().IsMatch(value))
        {
            return "[redacted]";
        }

        var clean = AddressPattern().Replace(value, "[address omitted]");
        var characters = clean[..Math.Min(clean.Length, MaximumLineLength)].ToCharArray();
        for (var index = 0; index < characters.Length; index++)
        {
            if (char.IsControl(characters[index]))
            {
                characters[index] = ' ';
            }
        }

        return new(characters);
    }

    /// <summary>Matches common secret field names and credential schemes.</summary>
    /// <returns>The sensitive field expression.</returns>
    [GeneratedRegex("password|passwd|secret|token|authorization|cookie|api[-_ ]?key|credential|bearer|private[-_ ]?key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SensitivePattern();

    /// <summary>Matches embedded addresses whose private components must not be retained.</summary>
    /// <returns>The embedded address expression.</returns>
    [GeneratedRegex("[a-z][a-z0-9+.-]*://[^\\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    /// <summary>Appends a bounded line under the shared lock.</summary>
    /// <param name="destination">The destination buffer.</param>
    /// <param name="line">The sanitized line.</param>
    private void Append(Queue<string> destination, string line)
    {
        lock (_gate)
        {
            destination.Enqueue(line.Length > MaximumLineLength ? line[..MaximumLineLength] : line);
            while (destination.Count > MaximumLines)
            {
                _ = destination.Dequeue();
            }
        }
    }
}
