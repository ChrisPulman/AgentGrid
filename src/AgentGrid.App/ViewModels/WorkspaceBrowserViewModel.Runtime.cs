// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using AgentGrid.Engine.Browser;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns the process lifecycle, frame updates and local input.</summary>
internal sealed partial class WorkspaceBrowserViewModel
{
    /// <summary>Deadline for one interactive operation.</summary>
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Limit on local frame requests.</summary>
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(160);

    /// <summary>Shares the active shutdown across the stop button, profile manager and window close.</summary>
    private Task<bool> _shutdown = Task.FromResult(true);

    /// <summary>Stops the renderer and clears all window-local approvals.</summary>
    /// <returns>Whether the profile was released successfully.</returns>
    internal Task<bool> StopAsync()
    {
        if (_shutdown.IsCompleted && (_browser is not null || _stop is not null))
        {
            _shutdown = ShutdownAsync();
        }

        return _shutdown;
    }

    /// <summary>Forwards a pointer event within the rendered page.</summary>
    /// <param name="args">Mapped CSS coordinates.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Mouse(JsonObject args) => _ = InputAsync("Input.dispatchMouseEvent", args);

    /// <summary>Forwards a non-text key to the current page.</summary>
    /// <param name="args">Key and modifier data.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Key(JsonObject args) => _ = InputAsync("Input.dispatchKeyEvent", args);

    /// <summary>Forwards text entered in the viewport.</summary>
    /// <param name="text">User input.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Insert(string text) => _ = InputAsync("Input.insertText", new() { [nameof(text)] = text });

    /// <summary>Identifies recoverable local runtime failures.</summary>
    /// <param name="error">Exception to classify.</param>
    /// <returns>Whether to offer a status message.</returns>
    private static bool Recoverable(Exception error) =>
        error is IOException or InvalidOperationException or ArgumentException or TimeoutException or UnauthorizedAccessException
        or OperationCanceledException or System.ComponentModel.Win32Exception or InvalidDataException or FormatException;

    /// <summary>Releases the current session before offering the profile for reuse.</summary>
    /// <returns>Whether the browser and profile were released successfully.</returns>
    private async Task<bool> ShutdownAsync()
    {
        var stop = _stop;
        var browser = _browser;
        var frames = _frames;
        _stop = null;
        Status = "Closing browser and releasing the profile…";
        _frames = Task.CompletedTask;
        ClearApproval();
        Selected = null;
        Tabs.Clear();
        ClearFrame?.Invoke();
        try
        {
            using (stop)
            await using (browser)
            {
                if (stop is not null)
                {
                    await stop.CancelAsync();
                    await frames;
                }
            }

            Status = "Browser stopped. Profile data stays on this computer.";
            return true;
        }
        catch (Exception error) when (Recoverable(error))
        {
            Status = $"Browser shutdown failed. {error.Message}";
            return false;
        }
        finally
        {
            _browser = null;
            Raise(nameof(Running));
        }
    }

    /// <summary>Serializes owner actions and limits their lifetime.</summary>
    /// <param name="work">Action for the current window.</param>
    /// <returns>Completion including status reporting.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (Busy || _disposed || !_shutdown.IsCompleted)
        {
            return;
        }

        Busy = true;
        _stop ??= new();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(OperationTimeout);
        try
        {
            await work(timeout.Token);
        }
        catch (Exception error) when (Recoverable(error))
        {
            Status = error is ArgumentException ? error.Message : "Browser operation failed. Check the executable, profile and page connection.";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Starts Chromium only in an owned data directory.</summary>
    /// <param name="token">Startup deadline.</param>
    /// <returns>Ready browser.</returns>
    private async Task<BrowserSession> StartAsync(CancellationToken token)
    {
        if (_browser is not null)
        {
            return _browser;
        }

        var session = new BrowserSession { RepositoryBrowsing = UserOnly };
        try
        {
            Profile ??= Profiles.Create(DefaultName);
            var path = Profiles.DirectoryFor(Profile);
            await session.StartAsync(Executable, path, token);
            token.ThrowIfCancellationRequested();
            _browser = session;
            _frames = PumpAsync(session, _stop!.Token);
            Raise(nameof(Running));
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    /// <summary>Captures only the active tab, discarding stale frames on selection changes.</summary>
    /// <param name="browser">Active browser session.</param>
    /// <param name="token">Process lifetime.</param>
    /// <returns>Completion when stopped.</returns>
    private async Task PumpAsync(BrowserSession browser, CancellationToken token)
    {
        using var timer = new PeriodicTimer(FrameInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!Busy && Selected is { } tab)
                {
                    await UpdateFrameAsync(browser, tab, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The owner closed this profile.
        }
    }

    /// <summary>Updates location, diagnostics and the current bitmap together.</summary>
    /// <param name="browser">Active browser.</param>
    /// <param name="tab">Requested page.</param>
    /// <param name="token">Process lifetime.</param>
    /// <returns>Completion of one frame.</returns>
    private async Task UpdateFrameAsync(BrowserSession browser, BrowserTab tab, CancellationToken token)
    {
        try
        {
            var before = tab.Url;
            await browser.LocationAsync(tab, token);
            var frame = await browser.CaptureAsync(tab, token);
            if (Selected != tab || token.IsCancellationRequested)
            {
                return;
            }

            if (Address == before)
            {
                Address = tab.Url;
            }

            if (tab.Blocked)
            {
                Status = "Navigation blocked. Open a new tab to approve another origin.";
            }

            ConsoleLog = tab.Diagnostics.ConsoleLog;
            NetworkLog = tab.Diagnostics.NetworkLog;
            Frame?.Invoke(frame, Width, Height);
        }
        catch (Exception error) when (Recoverable(error) && !token.IsCancellationRequested)
        {
            Status = "Page unavailable. Close the tab or restart the browser.";
        }
    }

    /// <summary>Sends input exclusively to the page selected when the event arrived.</summary>
    /// <param name="method">Approved operation.</param>
    /// <param name="args">Input parameters.</param>
    /// <returns>Completion of input.</returns>
    private async Task InputAsync(string method, JsonObject args)
    {
        if (Busy || _browser is null || Selected is not { } tab || _stop is null)
        {
            return;
        }

        try
        {
            await _browser.InputAsync(tab, method, args, _stop.Token);
        }
        catch (Exception error) when (Recoverable(error))
        {
            Status = "Input unavailable. Check the active tab.";
        }
    }
}
