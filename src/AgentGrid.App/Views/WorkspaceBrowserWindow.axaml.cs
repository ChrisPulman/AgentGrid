// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Hosts the Master-owned isolated workspace browser and its explicit consent controls.</summary>
internal sealed partial class WorkspaceBrowserWindow : Window
{
    /// <summary>Desktop viewport width.</summary>
    private const int DesktopWidth = 1280;

    /// <summary>Desktop viewport height.</summary>
    private const int DesktopHeight = 800;

    /// <summary>Tablet viewport width.</summary>
    private const int TabletWidth = 768;

    /// <summary>Tablet viewport height.</summary>
    private const int TabletHeight = 1024;

    /// <summary>Mobile viewport width.</summary>
    private const int MobileWidth = 390;

    /// <summary>Mobile viewport height.</summary>
    private const int MobileHeight = 844;

    /// <summary>Confirmation dialog width.</summary>
    private const int DialogWidth = 460;

    /// <summary>Confirmation dialog outer padding.</summary>
    private const int DialogPadding = 24;

    /// <summary>Confirmation dialog content spacing.</summary>
    private const int DialogSpacing = 18;

    /// <summary>Confirmation action spacing.</summary>
    private const int ActionSpacing = 10;

    /// <summary>The browser session owned by this window.</summary>
    private readonly WorkspaceBrowserViewModel _model;

    /// <summary>Whether queued frames must be discarded.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceBrowserWindow"/> class.</summary>
    /// <param name="model">Workspace browser session.</param>
    internal WorkspaceBrowserWindow(WorkspaceBrowserViewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        BrowserApproval.PropertyChanged += OnApprovalVisibility;
        BrowserControlDecision.PropertyChanged += OnApprovalVisibility;
        BrowserViewport.Mouse += model.Mouse;
        BrowserViewport.Key += model.Key;
        BrowserViewport.Insert += model.Insert;
        model.Frame += OnFrame;
        model.ClearFrame += OnClearFrame;
        Closed += OnClosed;
    }

    /// <summary>Brings pending requests ahead of optional agent controls without granting access.</summary>
    /// <param name="sender">The approval panel.</param>
    /// <param name="args">Changed visual state.</param>
    internal void OnApprovalVisibility(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == IsVisibleProperty && sender is Border { IsVisible: true } panel)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(static state => ((Border)state!).BringIntoView(), panel, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Reserves at least half the available area for the page when tools are open.</summary>
    /// <param name="sender">The browser area.</param>
    /// <param name="args">The resized content area.</param>
    internal void OnBrowserAreaSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        const double ToolsFraction = 0.5;
        BrowserDevTools.MaxHeight = args.NewSize.Height * ToolsFraction;
    }

    /// <summary>Navigates to the typed address.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnGo(object? sender, RoutedEventArgs args) => await _model.GoAsync();

    /// <summary>Starts a new tab.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnNewTab(object? sender, RoutedEventArgs args) => await _model.NewTabAsync();

    /// <summary>Navigates to a saved bookmark through the normal origin approval flow.</summary>
    /// <param name="sender">Bookmark control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnBookmark(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: string address })
        {
            return;
        }

        _model.Address = address;
        await _model.GoAsync();
    }

    /// <summary>Closes the selected tab.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCloseTab(object? sender, RoutedEventArgs args) => await _model.CloseTabAsync();

    /// <summary>Moves back through the selected tab history.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnBack(object? sender, RoutedEventArgs args) => await _model.BackAsync();

    /// <summary>Moves forward through the selected tab history.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnForward(object? sender, RoutedEventArgs args) => await _model.ForwardAsync();

    /// <summary>Reloads the selected tab.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnReload(object? sender, RoutedEventArgs args) => await _model.ReloadAsync();

    /// <summary>Approves only the pending exact origin.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnApprove(object? sender, RoutedEventArgs args) => await _model.ApproveAsync();

    /// <summary>Stops browser processes and all current tabs.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnStop(object? sender, RoutedEventArgs args) => await _model.StopAsync();

    /// <summary>Asks before removing cookies from the active profile.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCookies(object? sender, RoutedEventArgs args)
    {
        if (await ConfirmAsync("Clear profile cookies?", "This signs you out of websites in the selected workspace profile.", "Clear cookies"))
        {
            await _model.ClearCookiesAsync();
        }
    }

    /// <summary>Stops a running browser before editing profiles.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnProfiles(object? sender, RoutedEventArgs args)
    {
        if (_model.Running && !await ConfirmAsync("Manage browser profiles?", "The current browser and all its tabs will close before you manage profile data.", "Close tabs and continue"))
        {
            return;
        }

        if (_model.Busy || !await _model.StopAsync())
        {
            return;
        }

        var manager = new BrowserProfilesWindow(_model.Profiles, _model.Profile);
        var profile = await manager.ShowDialog<AgentGrid.App.Services.Browsing.BrowserProfile?>(this);
        _model.UseProfile(profile);
    }

    /// <summary>Applies the desktop viewport preset.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDesktop(object? sender, RoutedEventArgs args) => await _model.ResizeAsync(DesktopWidth, DesktopHeight);

    /// <summary>Applies the tablet viewport preset.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnTablet(object? sender, RoutedEventArgs args) => await _model.ResizeAsync(TabletWidth, TabletHeight);

    /// <summary>Applies the mobile viewport preset.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnMobile(object? sender, RoutedEventArgs args) => await _model.ResizeAsync(MobileWidth, MobileHeight);

    /// <summary>Navigates when Enter is pressed in the address field.</summary>
    /// <param name="sender">Address field.</param>
    /// <param name="args">Keyboard event.</param>
    internal async void OnAddressKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter)
        {
            return;
        }

        args.Handled = true;
        await _model.GoAsync();
    }

    /// <summary>Shows a cancellable confirmation with the safe action focused.</summary>
    /// <param name="title">Dialog title.</param>
    /// <param name="message">Consequences of proceeding.</param>
    /// <param name="action">Explicit affirmative action.</param>
    /// <returns>Whether the user chose to proceed.</returns>
    internal Task<bool> ConfirmAsync(string title, string message, string action)
    {
        var dialog = new Window { Title = title, Width = DialogWidth, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var cancel = ButtonPresentation.Create("Cancel", "Caption-close");
        cancel.IsCancel = true;
        var confirm = ButtonPresentation.Create(action, "Caption-check");
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        dialog.Content = new StackPanel
        {
            Margin = new(DialogPadding),
            Spacing = DialogSpacing,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = ActionSpacing, Children = { cancel, confirm } },
            },
        };
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(this);
    }

    /// <summary>Displays frames received on the UI thread and ignores late frames after closure.</summary>
    /// <param name="jpeg">Encoded frame.</param>
    /// <param name="width">Viewport width.</param>
    /// <param name="height">Viewport height.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnFrame(byte[] jpeg, int width, int height)
    {
        if (!_closed)
        {
            BrowserViewport.Present(jpeg, width, height);
        }
    }

    /// <summary>Removes stale pixels after navigation or tab closure.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnClearFrame()
    {
        if (!_closed)
        {
            BrowserViewport.Clear();
        }
    }

    /// <summary>Unsubscribes inputs and frames before disposing the browser session.</summary>
    /// <param name="sender">Closed window.</param>
    /// <param name="args">Close event.</param>
    private async void OnClosed(object? sender, EventArgs args)
    {
        _closed = true;
        _model.Frame -= OnFrame;
        _model.ClearFrame -= OnClearFrame;
        BrowserViewport.Mouse -= _model.Mouse;
        BrowserViewport.Key -= _model.Key;
        BrowserViewport.Insert -= _model.Insert;
        BrowserViewport.Dispose();
        await _model.DisposeAsync();
    }
}
