// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows the known agents a host does not have.</summary>
internal sealed partial class MissingAgentsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="MissingAgentsView"/> class.</summary>
    public MissingAgentsView()
    {
        InitializeComponent();
        List.SizeChanged += OnListSized;
    }

    /// <summary>Brings the list into view when it opens. It is below the button and often outside the window.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">Its old and new size.</param>
    private void OnListSized(object? sender, SizeChangedEventArgs args)
    {
        if (args.PreviousSize.Height == 0 && args.NewSize.Height > 0)
        {
            // The page only knows its new length when the layout is done.
            Dispatcher.UIThread.Post(List.BringIntoView, DispatcherPriority.Loaded);
        }
    }
}
