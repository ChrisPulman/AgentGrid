// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows a conversation with its sub-tasks.</summary>
internal sealed partial class ThreadView : UserControl
{
    /// <summary>The distance from the end that still counts as the end.</summary>
    private const double Tolerance = 24;

    /// <summary>Whether the newest text stays in view.</summary>
    private bool _isFollowing = true;

    /// <summary>Initializes a new instance of the <see cref="ThreadView"/> class.</summary>
    public ThreadView()
    {
        InitializeComponent();
        Scroller.ScrollChanged += OnScrollChanged;
    }

    /// <summary>Shows the latest event after an explicit jump from the activity inbox.</summary>
    internal void FollowLatest()
    {
        _isFollowing = true;
        UpdateLayout();
        Scroller.ScrollToEnd();
    }

    /// <summary>Keeps the newest text in view until the user scrolls up.</summary>
    /// <param name="sender">The scroll viewer.</param>
    /// <param name="args">What changed.</param>
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs args)
    {
        if (args.ExtentDelta.Y != 0 || args.ViewportDelta.Y != 0)
        {
            if (_isFollowing)
            {
                Scroller.ScrollToEnd();
            }

            return;
        }

        _isFollowing = Scroller.Offset.Y + Scroller.Viewport.Height >= Scroller.Extent.Height - Tolerance;
    }
}
