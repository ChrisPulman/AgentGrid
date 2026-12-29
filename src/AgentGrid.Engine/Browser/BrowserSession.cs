// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Owns a Chromium process, its isolated profile and its granted page targets.</summary>
internal sealed partial class BrowserSession : IAsyncDisposable
{
    /// <summary>Maximum number of visible tabs per session.</summary>
    private const int TabLimit = 12;

    /// <summary>Target identity field.</summary>
    private const string TargetKey = "targetId";

    /// <summary>New documents start here before interception is enabled.</summary>
    private const string Blank = "about:blank";

    /// <summary>Bound on graceful shutdown.</summary>
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Bound on initial target attachment.</summary>
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Chromium process for this profile.</summary>
    private readonly BrowserProcess _process = new();

    /// <summary>Connection to the owned process.</summary>
    private readonly BrowserWire _wire = new();

    /// <summary>Only these sessions can receive input and return frames.</summary>
    private readonly ConcurrentDictionary<string, BrowserTab> _tabs = new();

    /// <summary>Correlates target creation responses and asynchronous attach events.</summary>
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _attachments = new();

    /// <summary>Ends inflight interception when disposing.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Indicates the browser has connected.</summary>
    private bool _connected;

    /// <summary>Gets whether only an offline reply frame may run in this process.</summary>
    internal bool Offline { get; init; }

    /// <summary>Gets whether this user-only session permits repository provider sign-in redirects.</summary>
    internal bool RepositoryBrowsing { get; init; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        // Unwind the transport first, then the owned process group and finally the cancellation source.
        using var lifetime = _stop;
        await using var process = _process.ConfigureAwait(false);
        await using var transport = _wire.ConfigureAwait(false);
        _wire.Received -= OnEvent;
        await _stop.CancelAsync().ConfigureAwait(false);
        _tabs.Clear();
        if (!_connected)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(ShutdownTimeout);
        try
        {
            _ = await _wire.CallAsync("Browser.close", null, null, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Chromium can close the debugging transport before the response arrives.
        }
    }

    /// <summary>Opens a private browser with downloads denied and new pages paused.</summary>
    /// <param name="executable">Owner-selected Chromium binary.</param>
    /// <param name="folder">Managed profile path.</param>
    /// <param name="token">Startup cancellation.</param>
    /// <returns>Completion of setup.</returns>
    internal async Task StartAsync(string executable, string folder, CancellationToken token)
    {
        var endpoint = await _process.StartAsync(executable, folder, Offline, token).ConfigureAwait(false);
        _wire.Received += OnEvent;
        await _wire.ConnectAsync(endpoint, token).ConfigureAwait(false);
        _connected = true;
        _ = await _wire.CallAsync("Browser.setDownloadBehavior", new() { ["behavior"] = "deny" }, null, token).ConfigureAwait(false);
        JsonObject attach = new() { ["autoAttach"] = true, ["waitForDebuggerOnStart"] = true, ["flatten"] = true, ["filter"] = new JsonArray(new JsonObject { ["type"] = "page" }) };
        _ = await _wire.CallAsync("Target.setAutoAttach", attach, null, token).ConfigureAwait(false);
    }

    /// <summary>Creates one page, prepares its fixed scope, then navigates.</summary>
    /// <param name="address">Approved initial URL.</param>
    /// <param name="width">Viewport width.</param>
    /// <param name="height">Viewport height.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The owned tab.</returns>
    /// <exception cref="ArgumentException">Invalid initial address.</exception>
    /// <exception cref="InvalidOperationException">Tab capacity reached.</exception>
    internal async Task<BrowserTab> OpenAsync(Uri address, int width, int height, CancellationToken token)
    {
        if (Offline || !BrowserAddress.Permitted(address))
        {
            throw new ArgumentException("Unsupported workspace address.", nameof(address));
        }

        if (_tabs.Count >= TabLimit)
        {
            throw new InvalidOperationException("Close a tab before opening another.");
        }

        var created = await _wire.CallAsync("Target.createTarget", new() { ["url"] = Blank }, null, token).ConfigureAwait(false);
        var target = created.GetProperty(TargetKey).GetString()!;
        try
        {
            var session = await Attachment(target).Task.WaitAsync(AttachTimeout, token).ConfigureAwait(false);
            var tab = new BrowserTab(target, session, address);
            _tabs[session] = tab;
            await ConfigureAsync(tab, width, height, token).ConfigureAwait(false);
            await NavigateAsync(tab, address, token).ConfigureAwait(false);
            return tab;
        }
        catch
        {
            await DiscardAsync(target).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _ = _attachments.TryRemove(target, out _);
        }
    }

    /// <summary>Closes one owned page.</summary>
    /// <param name="tab">Page in this profile.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of target shutdown.</returns>
    internal async Task CloseAsync(BrowserTab tab, CancellationToken token)
    {
        Require(tab);
        _ = await _wire.CallAsync("Target.closeTarget", new() { [TargetKey] = tab.Target }, null, token).ConfigureAwait(false);
        _ = _tabs.TryRemove(tab.Session, out _);
    }

    /// <summary>Clears all cookies inside this dedicated profile.</summary>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of cookie removal.</returns>
    internal async Task ClearCookiesAsync(CancellationToken token) =>
        _ = await _wire.CallAsync("Storage.clearCookies", null, null, token).ConfigureAwait(false);

    /// <summary>Prepares only the new page before releasing its initial pause.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="width">Viewport width.</param>
    /// <param name="height">Viewport height.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of target setup.</returns>
    private async Task ConfigureAsync(BrowserTab tab, int width, int height, CancellationToken token)
    {
        string[] commands = ["Page.enable", "Runtime.enable", "Network.enable"];
        foreach (var command in commands)
        {
            _ = await CallAsync(tab, command, null, token).ConfigureAwait(false);
        }

        _ = await CallAsync(tab, "Page.setLifecycleEventsEnabled", new() { ["enabled"] = true }, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Network.setBypassServiceWorker", new() { ["bypass"] = true }, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Page.setInterceptFileChooserDialog", new() { ["enabled"] = true }, token).ConfigureAwait(false);
        JsonObject filter = new() { ["patterns"] = new JsonArray(new JsonObject { ["resourceType"] = "Document" }) };
        _ = await CallAsync(tab, "Fetch.enable", filter, token).ConfigureAwait(false);
        await ResizeAsync(tab, width, height, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Runtime.runIfWaitingForDebugger", null, token).ConfigureAwait(false);
    }

    /// <summary>Resolves target attachment in either arrival order.</summary>
    /// <param name="id">Owned target ID.</param>
    /// <returns>Session promise.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TaskCompletionSource<string> Attachment(string id) => _attachments.GetOrAdd(id, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>Checks identity before using a tab.</summary>
    /// <param name="tab">Owned page.</param>
    /// <exception cref="InvalidOperationException">The tab is not active in this process.</exception>
    private void Require(BrowserTab tab)
    {
        if (!_tabs.TryGetValue(tab.Session, out var owned) || owned != tab)
        {
            throw new InvalidOperationException("This tab is no longer open in the current profile.");
        }
    }

    /// <summary>Calls a fixed browser operation in an owned tab.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="method">Protocol method.</param>
    /// <param name="args">Parameters.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Command response.</returns>
    private Task<JsonElement> CallAsync(BrowserTab tab, string method, JsonObject? args, CancellationToken token)
    {
        Require(tab);
        return _wire.CallAsync(method, args, tab.Session, token);
    }

    /// <summary>Checks a document against its original scope and the user-only provider allowlist.</summary>
    /// <param name="tab">Owned tab.</param>
    /// <param name="address">Requested document.</param>
    /// <returns>Whether navigation is permitted.</returns>
    private bool Allows(BrowserTab tab, Uri address) => BrowserAddress.Matches(tab.Origin, address)
        || (RepositoryBrowsing && RepositoryBrowserAddress.Permitted(tab.Origin) && RepositoryBrowserAddress.Permitted(address));
}
