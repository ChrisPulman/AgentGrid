// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>An immutable, bounded request shown verbatim for owner consent.</summary>
internal sealed record BrowserAction
{
    /// <summary>Initializes a new instance of the <see cref="BrowserAction"/> class.</summary>
    /// <param name="kind">Fixed operation.</param>
    /// <param name="summary">Exact JSON arguments.</param>
    /// <param name="width">Approved viewport width.</param>
    /// <param name="height">Approved viewport height.</param>
    private BrowserAction(string kind, string summary, int width, int height)
    {
        Kind = kind;
        Summary = summary;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the fixed operation.</summary>
    internal string Kind { get; }

    /// <summary>Gets the complete escaped arguments for consent.</summary>
    internal string Summary { get; }

    /// <summary>Gets the approved viewport width.</summary>
    internal int Width { get; }

    /// <summary>Gets the approved viewport height.</summary>
    internal int Height { get; }

    /// <summary>Gets the navigation destination.</summary>
    internal Uri? Address { get; private init; }

    /// <summary>Gets text to insert.</summary>
    internal string Text { get; private init; } = string.Empty;

    /// <summary>Gets the viewport horizontal coordinate.</summary>
    internal int X { get; private init; }

    /// <summary>Gets the viewport vertical coordinate.</summary>
    internal int Y { get; private init; }

    /// <summary>Parses exactly one supported string-array operation.</summary>
    /// <param name="request">Untrusted JSON request.</param>
    /// <param name="tab">Tab with an immutable origin grant.</param>
    /// <param name="width">Current viewport width.</param>
    /// <param name="height">Current viewport height.</param>
    /// <returns>A validated request.</returns>
    /// <exception cref="ArgumentException">Invalid or unbounded arguments.</exception>
    internal static BrowserAction Parse(string request, BrowserTab tab, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tab);
        const int minimum = 240;
        const int maximum = 2_560;
        const int maxLength = 8192;
        if (request.Length > maxLength || width is < minimum or > maximum || height is < minimum or > maximum)
        {
            throw new ArgumentException("Browser request or viewport exceeds its bound.", nameof(request));
        }

        var items = Arguments(request);
        var action = new BrowserAction(items[0], new JsonArray(Array.ConvertAll(items, static s => (JsonNode?)s)).ToJsonString(), width, height);
        return items switch
        {
            ["status" or "inspect" or "screenshot"] => action,
            ["navigate", var url] => action with { Address = Destination(tab, url) },
            ["type", var text] => action with { Text = ValidateText(text) },
            ["click", var left, var top] => action with { X = Coordinate(left, width), Y = Coordinate(top, height) },
            _ => throw new ArgumentException("Unsupported browser operation or arguments.", nameof(request)),
        };
    }

    /// <summary>Extracts the bounded argument vector.</summary>
    /// <param name="request">Raw request.</param>
    /// <returns>The strings.</returns>
    /// <exception cref="ArgumentException">Malformed action.</exception>
    private static string[] Arguments(string request)
    {
        const int depth = 2;
        const int maxCount = 3;
        const string Invalid = "Use one supported JSON array of strings.";
        try
        {
            using var document = JsonDocument.Parse(request, new() { MaxDepth = depth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() is < 1 or > maxCount)
            {
                throw new ArgumentException(Invalid, nameof(request));
            }

            var items = new string[root.GetArrayLength()];
            for (var index = 0; index < items.Length; index++)
            {
                if (root[index].ValueKind != JsonValueKind.String)
                {
                    throw new ArgumentException(Invalid, nameof(request));
                }

                items[index] = root[index].GetString()!;
            }

            return items;
        }
        catch (JsonException error)
        {
            throw new ArgumentException(Invalid, nameof(request), error);
        }
    }

    /// <summary>Limits a navigation to the assigned origin.</summary>
    /// <param name="tab">Approved tab.</param>
    /// <param name="url">Requested location.</param>
    /// <returns>An approved address.</returns>
    /// <exception cref="ArgumentException">Outside the origin.</exception>
    private static Uri Destination(BrowserTab tab, string url)
    {
        var address = BrowserAddress.Parse(url);
        return BrowserAddress.Matches(tab.Origin, address) ? address : throw new ArgumentException("Outside the assigned origin.", nameof(url));
    }

    /// <summary>Validates text insertion without control keys.</summary>
    /// <param name="text">Requested text.</param>
    /// <returns>Validated text.</returns>
    /// <exception cref="ArgumentException">Invalid text.</exception>
    private static string ValidateText(string text)
    {
        const int limit = 4_096;
        if (text.Length is 0 or > limit)
        {
            throw new ArgumentException("Invalid input length.", nameof(text));
        }

        foreach (var character in text)
        {
            if (char.IsControl(character) && character is not ('\r' or '\n' or '\t'))
            {
                throw new ArgumentException("Unsupported control character.", nameof(text));
            }
        }

        return text;
    }

    /// <summary>Checks one viewport coordinate.</summary>
    /// <param name="value">CSS pixel coordinate.</param>
    /// <param name="limit">Viewport extent.</param>
    /// <returns>Validated position.</returns>
    /// <exception cref="ArgumentException">Outside the viewport.</exception>
    private static int Coordinate(string value, int limit)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var coordinate) || coordinate < 0 || coordinate >= limit)
        {
            throw new ArgumentException("Outside the viewport.", nameof(value));
        }

        return coordinate;
    }
}
