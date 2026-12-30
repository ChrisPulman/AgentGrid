// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Browser;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews destination scope and maintains the active tab set.</summary>
internal sealed partial class WorkspaceBrowserViewModel
{
    /// <summary>Navigates the current tab or requests a new origin.</summary>
    /// <returns>Navigation completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task GoAsync() => RequestAsync(false, null);

    /// <summary>Opens an independently scoped tab.</summary>
    /// <returns>Navigation completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NewTabAsync() => RequestAsync(true, null);

    /// <summary>Consumes only the exact destination still awaiting approval.</summary>
    /// <returns>Navigation completion.</returns>
    internal Task ApproveAsync() => _pending is null ? Task.CompletedTask : RequestAsync(true, _pending);

    /// <summary>Moves to an earlier in-scope entry.</summary>
    /// <returns>History update.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BackAsync() => MoveAsync(-1);

    /// <summary>Moves to a later in-scope entry.</summary>
    /// <returns>History update.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ForwardAsync() => MoveAsync(1);

    /// <summary>Retests the current location.</summary>
    /// <returns>Page refresh.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReloadAsync() => MoveAsync(0);

    /// <summary>Clears only the active profile's cookies.</summary>
    /// <returns>Completion of cookie deletion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClearCookiesAsync() => RunAsync(async token =>
    {
        var session = await StartAsync(token);
        await session.ClearCookiesAsync(token);
        Status = "Profile cookies cleared. Open pages can create new cookies.";
    });

    /// <summary>Closes the selected target and releases an empty browser.</summary>
    /// <returns>Completion of close.</returns>
    internal async Task CloseTabAsync()
    {
        if (Busy || Selected is not { } tab || _browser is null)
        {
            return;
        }

        await RunAsync(async token =>
        {
            await _browser.CloseAsync(tab, token);
            _ = Tabs.Remove(tab);
            Selected = Tabs.Count == 0 ? null : Tabs[^1];
        });
        if (Tabs.Count == 0)
        {
            await StopAsync();
        }
    }

    /// <summary>Sets the viewport for all tabs in this workspace.</summary>
    /// <param name="width">CSS width.</param>
    /// <param name="height">CSS height.</param>
    /// <returns>Completion of the viewport changes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ResizeAsync(int width, int height) => RunAsync(async token =>
    {
        if (_browser is not null)
        {
            foreach (var tab in Tabs)
            {
                await _browser.ResizeAsync(tab, width, height, token);
            }
        }

        var current = Profile ?? Profiles.Create(DefaultName);
        var resized = current with { Width = width, Height = height };
        Profiles.Save(resized);
        Profile = resized;
        Width = width;
        Height = height;
    });

    /// <summary>Decides whether the owner must review a new HTTPS origin.</summary>
    /// <param name="fresh">Whether to create a tab.</param>
    /// <param name="approved">The exact URL approved on this click.</param>
    /// <returns>Navigation completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task RequestAsync(bool fresh, Uri? approved) => RunAsync(async token =>
    {
        var address = BrowserAddress.Parse(Address.Trim());
        var current = Selected;
        var same = !fresh && current is not null && BrowserAddress.Matches(current.Origin, address);
        if (!same && !BrowserAddress.Local(address) && approved?.AbsoluteUri != address.AbsoluteUri)
        {
            _pending = address;
            Raise(nameof(PendingOrigin));
            Raise(nameof(NeedsApproval));
            Status = "Approve this HTTPS origin to open a separate tab.";
            return;
        }

        ClearApproval();
        var browser = await StartAsync(token);
        if (same)
        {
            await browser.NavigateAsync(current!, address, token);
            Address = current!.Url;
        }
        else
        {
            var page = await browser.OpenAsync(address, Width, Height, token);
            token.ThrowIfCancellationRequested();
            Tabs.Add(page);
            Selected = page;
        }

        Status = $"Scoped to {address.GetLeftPart(UriPartial.Authority)}";
    });

    /// <summary>Uses only the selected page's navigation history.</summary>
    /// <param name="direction">One step forward or backward, or zero to reload.</param>
    /// <returns>History completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task MoveAsync(int direction) => RunAsync(async token =>
    {
        if (_browser is null || Selected is not { } tab)
        {
            return;
        }

        ClearApproval();
        Address = tab.Url;
        if (direction == 0)
        {
            await _browser.NavigateAsync(tab, new(tab.Url), token);
        }
        else
        {
            await _browser.LocationAsync(tab, token, direction);
        }
    });
}
