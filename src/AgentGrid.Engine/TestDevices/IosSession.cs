// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Owns an Appium session without resetting or shutting down the simulator.</summary>
/// <param name="client">The local Appium transport.</param>
/// <param name="sessionId">The exact session identifier.</param>
internal sealed class IosSession(HttpClient client, string sessionId) : IDeviceSession
{
    /// <summary>WebDriver response value property.</summary>
    private const string ValueProperty = "value";

    /// <summary>Number of coordinates representing one point.</summary>
    private const int CoordinatesPerPoint = 2;

    /// <summary>Maximum encoded screenshot reply size.</summary>
    private const int MaximumReplyBytes = 16 * 1024 * 1024;

    /// <summary>Size of the bounded response copy buffer.</summary>
    private const int BufferSize = 8192;

    /// <summary>Number of fields in a tap command.</summary>
    private const int TapFields = 3;

    /// <summary>Number of fields in a swipe command.</summary>
    private const int SwipeFields = 5;

    /// <summary>PNG image width field position.</summary>
    private const int WidthOffset = 16;

    /// <summary>PNG image height field position.</summary>
    private const int HeightOffset = 20;

    /// <summary>The owned session endpoint.</summary>
    private readonly string _path = $"session/{Uri.EscapeDataString(sessionId)}";

    /// <summary>Whether session cleanup has begun.</summary>
    private int _disposed;

    /// <inheritdoc/>
    public async Task<byte[]> ExecuteAsync(string command, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (command == "frame")
        {
            return await ScreenshotAsync(token).ConfigureAwait(false);
        }

        if (command is "portrait" or "landscape")
        {
            var body = $$"""{"orientation":"{{command.ToUpperInvariant()}}"}""";
            using var orientation = await SendAsync(client, HttpMethod.Post, $"{_path}/orientation", body, token).ConfigureAwait(false);
            return [];
        }

        var coordinates = ReadCoordinates(command);
        await ScaleCoordinatesAsync(coordinates, token).ConfigureAwait(false);
        using var result = await SendAsync(client, HttpMethod.Post, $"{_path}/actions", Actions(coordinates), token).ConfigureAwait(false);
        return [];
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        using var result = await SendAsync(client, HttpMethod.Delete, _path, null, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Sends an AOT-safe, bounded WebDriver request and detects protocol errors.</summary>
    /// <param name="http">The local transport.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The relative endpoint.</param>
    /// <param name="body">The optional JSON body.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The owned response document.</returns>
    /// <exception cref="IOException">Appium timed out or rejected a request.</exception>
    internal static async Task<JsonDocument> SendAsync(HttpClient http, HttpMethod method, string path, string? body, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            // XCUITest may have to build and launch WebDriverAgent on first use.
            const int setupSeconds = 100;
            const int commandSeconds = 30;
            var timeoutSeconds = method == HttpMethod.Post && path == "session" ? setupSeconds : commandSeconds;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            lifetime.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, lifetime.Token).ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
            var bytes = await ReadReplyAsync(response.Content, lifetime.Token).ConfigureAwait(false);
            return CheckReply(bytes);
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new IOException("Local Appium timed out.", exception);
        }
    }

    /// <summary>Reads one bounded Appium response without buffering an untrusted body first.</summary>
    /// <param name="content">The HTTP response content.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The response bytes.</returns>
    /// <exception cref="IOException">The response exceeds the frame limit.</exception>
    private static async Task<byte[]> ReadReplyAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaximumReplyBytes)
        {
            throw new IOException("Appium response exceeds the screenshot size limit.");
        }

        await using var source = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = new MemoryStream();
        var buffer = new byte[BufferSize];
        while (true)
        {
            var count = await source.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0)
            {
                return destination.ToArray();
            }

            if (destination.Length + count > MaximumReplyBytes)
            {
                throw new IOException("Appium response exceeds the screenshot size limit.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
    }

    /// <summary>Detects WebDriver failures returned with successful HTTP status.</summary>
    /// <param name="bytes">The JSON response.</param>
    /// <returns>The checked response document.</returns>
    /// <exception cref="IOException">Appium returned a protocol error.</exception>
    private static JsonDocument CheckReply(byte[] bytes)
    {
        var document = JsonDocument.Parse(bytes);
        if (document.RootElement.TryGetProperty(ValueProperty, out var value) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("error", out var error))
        {
            var message = error.GetString();
            document.Dispose();
            throw new IOException($"Appium XCUITest: {message}");
        }

        return document;
    }

    /// <summary>Parses the supported input grammar before requesting device state.</summary>
    /// <param name="command">The pointer command.</param>
    /// <returns>Nonnegative screenshot coordinates.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    private static int[] ReadCoordinates(string command)
    {
        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var valid = parts.Length switch
        {
            TapFields => parts[0] == "tap",
            SwipeFields => parts[0] == "swipe",
            _ => false,
        };
        if (!valid)
        {
            throw new ArgumentException("Use frame, tap x y, swipe x1 y1 x2 y2, portrait or landscape.", nameof(command));
        }

        var coordinates = new int[parts.Length - 1];
        for (var index = 0; index < coordinates.Length; index++)
        {
            if (!int.TryParse(parts[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out coordinates[index]))
            {
                throw new ArgumentException("Coordinates must be nonnegative integers.", nameof(command));
            }
        }

        return coordinates;
    }

    /// <summary>Creates one touch pointer action sequence.</summary>
    /// <param name="coordinates">Window point coordinates.</param>
    /// <returns>The AOT-safe WebDriver action JSON.</returns>
    private static string Actions(int[] coordinates)
    {
        var move = string.Create(CultureInfo.InvariantCulture, $"{{\"type\":\"pointerMove\",\"duration\":0,\"origin\":\"viewport\",\"x\":{coordinates[0]},\"y\":{coordinates[1]}}}");
        var end = coordinates.Length == SwipeFields - 1
            ? string.Create(CultureInfo.InvariantCulture, $",{{\"type\":\"pointerMove\",\"duration\":350,\"origin\":\"viewport\",\"x\":{coordinates[2]},\"y\":{coordinates[TapFields]}}}")
            : ",{\"type\":\"pause\",\"duration\":80}";
        return $$"""
            {"actions":[{"type":"pointer","id":"finger","parameters":{"pointerType":"touch"},"actions":[
            {{move}},{"type":"pointerDown","button":0}{{end}},{"type":"pointerUp","button":0}]}]}
            """;
    }

    /// <summary>Checks dimensions before scaling input coordinates.</summary>
    /// <param name="pixelWidth">Screenshot width.</param>
    /// <param name="pixelHeight">Screenshot height.</param>
    /// <param name="width">Viewport width.</param>
    /// <param name="height">Viewport height.</param>
    /// <exception cref="IOException">Dimensions are invalid.</exception>
    private static void ValidateDimensions(int pixelWidth, int pixelHeight, double width, double height)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            throw new IOException("The iOS screenshot or window has invalid dimensions.");
        }
    }

    /// <summary>Maps screenshot pixels onto the current WebDriver viewport points.</summary>
    /// <param name="coordinates">Coordinates to modify.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The mapping task.</returns>
    /// <exception cref="ArgumentException">Input lies outside the screenshot.</exception>
    private async Task ScaleCoordinatesAsync(int[] coordinates, CancellationToken token)
    {
        var png = await ScreenshotAsync(token).ConfigureAwait(false);
        var pixelWidth = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(WidthOffset, sizeof(int)));
        var pixelHeight = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(HeightOffset, sizeof(int)));
        using var window = await SendAsync(client, HttpMethod.Get, $"{_path}/window/rect", null, token).ConfigureAwait(false);
        var rect = window.RootElement.GetProperty(ValueProperty);
        var width = rect.GetProperty("width").GetDouble();
        var height = rect.GetProperty("height").GetDouble();
        ValidateDimensions(pixelWidth, pixelHeight, width, height);

        for (var index = 0; index < coordinates.Length; index++)
        {
            var horizontal = index % CoordinatesPerPoint == 0;
            var pixels = horizontal ? pixelWidth : pixelHeight;
            var points = horizontal ? width : height;
            if (coordinates[index] >= pixels)
            {
                throw new ArgumentException("Coordinates lie outside the current screenshot.", nameof(coordinates));
            }

            coordinates[index] = checked((int)(coordinates[index] * points / pixels));
        }
    }

    /// <summary>Decodes and validates the screenshot supplied by Appium.</summary>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The PNG screenshot.</returns>
    /// <exception cref="IOException">The screenshot is invalid.</exception>
    private async Task<byte[]> ScreenshotAsync(CancellationToken token)
    {
        using var screenshot = await SendAsync(client, HttpMethod.Get, $"{_path}/screenshot", null, token).ConfigureAwait(false);
        try
        {
            var png = Convert.FromBase64String(screenshot.RootElement.GetProperty(ValueProperty).GetString() ?? string.Empty);
            if (!DeviceFrame.IsPng(png) || png.Length < HeightOffset + sizeof(int))
            {
                throw new IOException("Appium returned an invalid PNG screenshot.");
            }

            return png;
        }
        catch (FormatException exception)
        {
            throw new IOException("Appium returned an invalid screenshot.", exception);
        }
    }
}
