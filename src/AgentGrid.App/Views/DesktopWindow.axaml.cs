// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews a single desktop window and explicit control requests.</summary>
internal sealed partial class DesktopWindow : Window
{
    /// <summary>The capture and control session owned by this window.</summary>
    private readonly DesktopViewModel _model;

    /// <summary>Initializes a new instance of the <see cref="DesktopWindow"/> class.</summary>
    /// <param name="model">The capture and control session.</param>
    internal DesktopWindow(DesktopViewModel model)
    {
        InitializeComponent();
        KeyDown += DialogKeys.Dismiss;
        _model = model;
        DataContext = model;
        Opened += OnOpened;
        RefreshButton.Click += OnRefresh;
        OpenLocalBrowserButton.Click += async (_, _) => await model.OpenLocalBrowserAsync();
        CaptureButton.Click += OnCapture;
        AttachButton.Click += OnAttach;
        InvokeLocalButton.Click += async (_, _) => await model.InvokeLocalAsync();
        GrantButton.Click += OnGrant;
        StopButton.Click += OnStop;
        ApproveButton.Click += OnApprove;
        CopyKeyButton.Click += OnCopyKey;
        DenyAction.Click += OnDeny;
        model.PropertyChanged += OnModelChanged;
        Closed += (_, _) =>
        {
            model.PropertyChanged -= OnModelChanged;
            model.Dispose();
        };
    }

    /// <summary>Initializes capture after the native owner handle exists.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    private async void OnOpened(object? sender, EventArgs args)
    {
        _model.OwnerHandle = TryGetPlatformHandle()?.Handle.ToInt64() ?? 0;
        await _model.RefreshAsync();
        _ = WindowChoice.Focus();
    }

    /// <summary>Brings explicit action approval to the foreground with Deny focused.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DesktopViewModel.Pending) || !_model.Pending)
        {
            return;
        }

        AgentControl.IsExpanded = true;
        Activate();
        _ = DenyAction.Focus();
        DenyAction.BringIntoView();
    }

    /// <summary>Refreshes available windows.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    private async void OnRefresh(object? sender, RoutedEventArgs args) => await _model.RefreshAsync();

    /// <summary>Captures the selected window for review.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    private async void OnCapture(object? sender, RoutedEventArgs args) => await _model.CaptureAsync();

    /// <summary>Adds only the reviewed capture to the unsent draft.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnAttach(object? sender, RoutedEventArgs args) => _model.Attach();

    /// <summary>Grants a bounded control session.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnGrant(object? sender, RoutedEventArgs args)
    {
        CopyHint.Text = "Set AGENTGRID_DESKTOP privately on the chosen node. Run agentgrid-node desktop status or desktop invoke <button-id>. "
            + "Review the request here. Never put the key in a prompt.";
        _model.Grant();
    }

    /// <summary>Revokes control immediately.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnStop(object? sender, RoutedEventArgs args) => _model.Stop();

    /// <summary>Rejects the pending action.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnDeny(object? sender, RoutedEventArgs args) => _model.Decide(false);

    /// <summary>Approves one pending action.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnApprove(object? sender, RoutedEventArgs args) => _model.Decide(true);

    /// <summary>Copies the credential only after an explicit user action.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The event details.</param>
    private async void OnCopyKey(object? sender, RoutedEventArgs args)
    {
        if (!_model.Ready || Clipboard is not { } clipboard)
        {
            CopyHint.Text = "Key or clipboard unavailable. Check the grant and try again.";
            return;
        }

        try
        {
            await clipboard.SetTextAsync(_model.Credential);
            CopyHint.Text = "Key copied. Set AGENTGRID_DESKTOP privately on the node, then clear the clipboard.";
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            CopyHint.Text = "Could not copy the key. Check clipboard access and try again.";
        }
    }
}
