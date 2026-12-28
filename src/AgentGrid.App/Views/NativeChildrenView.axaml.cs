// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows provider supplied native subagents beneath their parent task.</summary>
internal sealed partial class NativeChildrenView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="NativeChildrenView"/> class.</summary>
    public NativeChildrenView() => InitializeComponent();

    /// <summary>Stops the child associated with the activated control.</summary>
    /// <param name="sender">The selected child's stop button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnStop(object? sender, RoutedEventArgs args)
    {
        if (sender is Control { DataContext: NativeChildViewModel { CanStop: true } child } && DataContext is LaneViewModel lane && lane.SelectedChild == child)
        {
            await child.StopAsync();
        }
    }

    /// <summary>Sends a follow-up to the child associated with the activated control.</summary>
    /// <param name="sender">The selected child's send button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnSend(object? sender, RoutedEventArgs args)
    {
        if (sender is Control { DataContext: NativeChildViewModel { CanFollowUp: true } child } && DataContext is LaneViewModel lane && lane.SelectedChild == child)
        {
            await child.SendAsync();
        }
    }
}
