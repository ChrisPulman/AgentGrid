// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Exposes only the fixed tab operations used by the desktop.</summary>
internal sealed partial class BrowserSession
{
    /// <summary>Maximum viewport side.</summary>
    private const int MaxDimension = 2_560;

    /// <summary>Minimum viewport side.</summary>
    private const int MinDimension = 240;

    /// <summary>Image compression quality.</summary>
    private const int Quality = 85;

    /// <summary>Maximum document load wait.</summary>
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Delay between loading checks.</summary>
    private static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(25);

    /// <summary>Starts navigation inside one immutable origin.</summary>
    /// <param name="tab">Owned tab.</param>
    /// <param name="address">Explicit destination.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of document navigation.</returns>
    /// <exception cref="ArgumentException">Outside the approved origin.</exception>
    /// <exception cref="IOException">Navigation failed.</exception>
    internal async Task NavigateAsync(BrowserTab tab, Uri address, CancellationToken token)
    {
        if (!BrowserAddress.Matches(tab.Origin, address))
        {
            throw new ArgumentException("Open another origin in a separately approved tab.", nameof(address));
        }

        tab.Blocked = false;
        var response = await CallAsync(tab, "Page.navigate", new() { ["url"] = address.AbsoluteUri }, token).ConfigureAwait(false);
        if (tab.Blocked)
        {
            return;
        }

        if (response.TryGetProperty("errorText", out _))
        {
            throw new IOException("The page could not be opened. Check the address and connection.");
        }

        if (response.TryGetProperty("loaderId", out var id))
        {
            await AwaitDocumentAsync(tab, id.GetString(), token).ConfigureAwait(false);
        }

        await LocationAsync(tab, token).ConfigureAwait(false);
    }

    /// <summary>Resizes an owned rendering surface.</summary>
    /// <param name="tab">Active tab.</param>
    /// <param name="width">CSS width.</param>
    /// <param name="height">CSS height.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of emulation changes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Unsupported dimensions.</exception>
    internal async Task ResizeAsync(BrowserTab tab, int width, int height, CancellationToken token)
    {
        if (width is < MinDimension or > MaxDimension || height is < MinDimension or > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Choose dimensions from 240 to 2560.");
        }

        JsonObject args = new() { [nameof(width)] = width, [nameof(height)] = height, ["deviceScaleFactor"] = 1, ["mobile"] = false };
        _ = await CallAsync(tab, "Emulation.setDeviceMetricsOverride", args, token).ConfigureAwait(false);
    }

    /// <summary>Reads a local frame without saving it to disk.</summary>
    /// <param name="tab">Current tab.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>JPEG frame.</returns>
    internal async Task<byte[]> CaptureAsync(BrowserTab tab, CancellationToken token)
    {
        JsonObject args = new() { ["format"] = "jpeg", ["quality"] = Quality, ["fromSurface"] = true };
        var frame = await CallAsync(tab, "Page.captureScreenshot", args, token).ConfigureAwait(false);
        return Convert.FromBase64String(frame.GetProperty("data").GetString()!);
    }

    /// <summary>Sends keyboard or pointer input from the focused desktop surface.</summary>
    /// <param name="tab">Current tab.</param>
    /// <param name="method">One approved input method.</param>
    /// <param name="args">Local event properties.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of input.</returns>
    /// <exception cref="ArgumentException">Invalid input method.</exception>
    internal async Task InputAsync(BrowserTab tab, string method, JsonObject args, CancellationToken token)
    {
        if (method is not ("Input.dispatchMouseEvent" or "Input.dispatchKeyEvent" or "Input.insertText"))
        {
            throw new ArgumentException("Unsupported browser input.", nameof(method));
        }

        _ = await CallAsync(tab, method, args, token).ConfigureAwait(false);
    }

    /// <summary>Reads the current location, optionally moving by one history entry.</summary>
    /// <param name="tab">Current tab.</param>
    /// <param name="token">Cancellation.</param>
    /// <param name="move">History offset or zero.</param>
    /// <returns>Completion of the update.</returns>
    internal async Task LocationAsync(BrowserTab tab, CancellationToken token, int move = 0)
    {
        var history = await CallAsync(tab, "Page.getNavigationHistory", null, token).ConfigureAwait(false);
        var entries = history.GetProperty("entries");
        var index = history.GetProperty("currentIndex").GetInt32() + move;
        if (index < 0 || index >= entries.GetArrayLength())
        {
            return;
        }

        var entry = entries[index];
        if (!Uri.TryCreate(entry.GetProperty("url").GetString(), UriKind.Absolute, out var uri) || !BrowserAddress.Matches(tab.Origin, uri))
        {
            return;
        }

        if (move != 0)
        {
            tab.Blocked = false;
            JsonObject args = new() { ["entryId"] = entry.GetProperty("id").GetInt32() };
            _ = await CallAsync(tab, "Page.navigateToHistoryEntry", args, token).ConfigureAwait(false);
            return;
        }

        tab.Update(uri, entry.GetProperty("title").GetString() ?? string.Empty);
    }

    /// <summary>Bounds initial navigation while allowing background requests to continue.</summary>
    /// <param name="tab">Current tab.</param>
    /// <param name="id">Expected document loader.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of the wait.</returns>
    private static async Task AwaitDocumentAsync(BrowserTab tab, string? id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(LoadTimeout);
        try
        {
            while (!tab.Blocked && id != tab.Loaded)
            {
                await Task.Delay(PollDelay, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // A long-loading document can still be viewed in the viewport.
        }
    }
}
