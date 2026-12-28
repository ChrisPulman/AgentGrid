// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows the explicit consent and revocation controls.</summary>
internal sealed partial class BrowserSharingView : UserControl
{
    /// <summary>The one open guest review window for this browser panel.</summary>
    private GuestWindow? _guests;

    /// <summary>Initializes a new instance of the <see cref="BrowserSharingView"/> class.</summary>
    public BrowserSharingView() => InitializeComponent();

    /// <summary>Opens the isolated workspace browser.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnBrowser(object? sender, RoutedEventArgs args) => (TopLevel.GetTopLevel(this) as MainWindow)?.ShowWorkspaceBrowser();

    /// <summary>Opens or focuses the guest review without recreating its shared state.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    internal void OnGuests(object? sender, RoutedEventArgs args)
    {
        if (_guests is { } existing)
        {
            existing.Activate();
            return;
        }

        if (DataContext is not BrowserSharingViewModel model || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var window = new GuestWindow(model.Guests);
        _guests = window;
        window.Closed += (_, _) => _guests = null;
        window.Show(owner);
    }
}
