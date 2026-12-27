// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Asks the user before something is deleted.</summary>
internal sealed partial class ConfirmView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="ConfirmView"/> class.</summary>
    public ConfirmView() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            // The button that changes nothing gets the focus, so that Enter does not delete anything by mistake.
            Dispatcher.UIThread.Post(static button => ((Button)button!).Focus(), CloseButton, DispatcherPriority.Loaded);
        }
    }
}
