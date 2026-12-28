// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mcp;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Reviews assistant consent and revocation without persisting client credentials.</summary>
internal sealed partial class McpWindow : Window
{
    /// <summary>Master-owned access state.</summary>
    private readonly McpAccess _access;

    /// <summary>Whether queued state updates should be discarded.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="McpWindow"/> class.</summary>
    /// <param name="access">Master-owned consent and audit state.</param>
    internal McpWindow(McpAccess access)
    {
        InitializeComponent();
        _access = access;
        DataContext = new McpAccessViewModel(access);
        Activated += (_, _) => Model.Refresh();
        Opened += (_, _) =>
        {
            _access.Changed += OnChanged;
            Model.Refresh();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _access.Changed -= OnChanged;
            Model.ClearConfiguration();
        };
    }

    /// <summary>Gets the window's editor.</summary>
    private McpAccessViewModel Model => (McpAccessViewModel)DataContext!;

    /// <summary>Updates the originating window if still displayed.</summary>
    /// <param name="state">Consent window.</param>
    internal static void RefreshClient(object? state)
    {
        var window = (McpWindow)state!;
        if (!window._closed)
        {
            window.Model.Refresh();
        }
    }

    /// <summary>Creates a reviewed client grant.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Action event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnGrant(object? sender, RoutedEventArgs args) => Model.Grant();

    /// <summary>Applies a read-only preset.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Action event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnReadOnly(object? sender, RoutedEventArgs args) => Model.UseReadOnly();

    /// <summary>Revokes the selected client.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Action event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRevoke(object? sender, RoutedEventArgs args) => Model.Revoke();

    /// <summary>Discards newly generated configuration.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Action event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnHide(object? sender, RoutedEventArgs args) => Model.ClearConfiguration();

    /// <summary>Copies only the new client configuration selected by the operator.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Action event.</param>
    internal async void OnCopy(object? sender, RoutedEventArgs args)
    {
        if (!Model.HasConfiguration)
        {
            return;
        }

        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(Model.Configuration);
            Model.ReportCopy(true);
        }
        else
        {
            Model.ReportCopy(false);
        }
    }

    /// <summary>Refreshes only public access state on the UI thread.</summary>
    /// <param name="sender">Consent owner.</param>
    /// <param name="args">State event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChanged(object? sender, EventArgs args) => Dispatcher.UIThread.Post(RefreshClient, this);
}
