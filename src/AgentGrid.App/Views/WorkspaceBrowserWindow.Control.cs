// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Provides deliberate owner actions for scoped agent browser control.</summary>
internal sealed partial class WorkspaceBrowserWindow
{
    /// <summary>Grants the selected agent a short-lived browser capability.</summary>
    /// <param name="sender">Grant button.</param>
    /// <param name="args">Click event.</param>
    internal void OnGrantControl(object? sender, RoutedEventArgs args)
    {
        BrowserControlCopyStatus.Text = string.Empty;
        _model.GrantControl();
    }

    /// <summary>Revokes control and any pending action immediately.</summary>
    /// <param name="sender">Revoke button.</param>
    /// <param name="args">Click event.</param>
    internal void OnRevokeControl(object? sender, RoutedEventArgs args)
    {
        _model.RevokeControl();
        BrowserControlCopyStatus.Text = string.Empty;
    }

    /// <summary>Approves only the displayed action once.</summary>
    /// <param name="sender">Allow button.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAllowAction(object? sender, RoutedEventArgs args) => _model.Decide(true);

    /// <summary>Rejects the displayed action.</summary>
    /// <param name="sender">Deny button.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnDenyAction(object? sender, RoutedEventArgs args) => _model.Decide(false);

    /// <summary>Copies the capability only following the owner's explicit click.</summary>
    /// <param name="sender">Copy button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCopyControlKey(object? sender, RoutedEventArgs args)
    {
        if (!_model.Controlled || string.IsNullOrEmpty(_model.Credential))
        {
            BrowserControlCopyStatus.Text = "Grant control before copying a key.";
            return;
        }

        if (Clipboard is not { } clipboard)
        {
            BrowserControlCopyStatus.Text = "Clipboard unavailable. Try copying again when a clipboard is available.";
            return;
        }

        try
        {
            await clipboard.SetTextAsync(_model.Credential);
            BrowserControlCopyStatus.Text = "Key copied. Set AGENTGRID_BROWSER in the agent's environment. Treat this key as a secret.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            BrowserControlCopyStatus.Text = "Could not copy the key. Try copying again.";
        }
    }
}
