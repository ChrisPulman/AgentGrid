// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Shows a conversation with its sub-tasks.</summary>
internal sealed partial class ThreadView : UserControl, IDisposable
{
    /// <summary>The distance from the end that still counts as the end.</summary>
    private const double Tolerance = 24;

    /// <summary>The dedicated live region containing only generated tool-call labels.</summary>
    private readonly TextBlock _toolAnnouncement = new() { Width = 1, Height = 1, ClipToBounds = true, Focusable = false };

    /// <summary>Whether the newest text stays in view.</summary>
    private bool _isFollowing = true;

    /// <summary>The selected conversation's tool subscriptions.</summary>
    private ToolAnnouncementTracker? _toolTracker;

    /// <summary>Whether the view belongs to the active visual tree.</summary>
    private bool _isAttached;

    /// <summary>Initializes a new instance of the <see cref="ThreadView"/> class.</summary>
    public ThreadView()
    {
        InitializeComponent();
        Scroller.ScrollChanged += OnScrollChanged;
        TaskLanes.AddHandler(PointerWheelChangedEvent, OnActivityWheel, RoutingStrategies.Tunnel);
        DockPanel.SetDock(_toolAnnouncement, Dock.Top);
        if (Content is DockPanel panel)
        {
            panel.Children.Insert(0, _toolAnnouncement);
        }

        ToolAnnouncements = ToolAnnouncementMode.Polite;
        DataContextChanged += (_, _) => ObserveTools();
    }

    /// <summary>Gets or sets the urgency of tool announcements.</summary>
    internal ToolAnnouncementMode ToolAnnouncements
    {
        get;
        set
        {
            field = value;
            AutomationProperties.SetLiveSetting(_toolAnnouncement, value switch
            {
                ToolAnnouncementMode.Polite => AutomationLiveSetting.Polite,
                ToolAnnouncementMode.Assertive => AutomationLiveSetting.Assertive,
                _ => AutomationLiveSetting.Off,
            });
        }
    }

    /// <summary>Releases the active conversation subscriptions.</summary>
    public void Dispose()
    {
        _toolTracker?.Dispose();
        _toolTracker = null;
    }

    /// <summary>Shows the latest event after an explicit jump from the activity inbox.</summary>
    internal void FollowLatest()
    {
        _isFollowing = true;
        UpdateLayout();
        Scroller.ScrollToEnd();
    }

    /// <summary>Opens the CLI launcher on the original host.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnCli(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ThreadViewModel thread && TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main } owner
            && main.Handoff(thread) is { } model)
        {
            await new CliWindow(model).ShowDialog(owner);
        }
    }

    /// <summary>Begins observing the selected conversation without replaying its transcript.</summary>
    /// <param name="e">The visual attachment.</param>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        ObserveTools();
    }

    /// <summary>Releases the conversation when the view is no longer active.</summary>
    /// <param name="e">The visual detachment.</param>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        ObserveTools();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Scrolls the activity strip without moving the selected transcript.</summary>
    /// <param name="sender">The activity list.</param>
    /// <param name="args">Wheel motion over the cards.</param>
    private void OnActivityWheel(object? sender, PointerWheelEventArgs args)
    {
        if (args.Delta.Y == 0 || Math.Abs(args.Delta.X) > Math.Abs(args.Delta.Y) || args.KeyModifiers != KeyModifiers.None
            || TaskLanes.FindDescendantOfType<ScrollViewer>() is not { } scroll || scroll.Extent.Width <= scroll.Viewport.Width)
        {
            return;
        }

        const double fallbackStep = 160;
        var step = TaskLanes.ContainerFromIndex(0) is Control { Bounds.Width: > 0 } item ? item.Bounds.Width + item.Margin.Left + item.Margin.Right : fallbackStep;
        var x = Math.Clamp(scroll.Offset.X - (args.Delta.Y * step), 0, scroll.Extent.Width - scroll.Viewport.Width);
        scroll.Offset = scroll.Offset.WithX(x);
        args.Handled = true;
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

    /// <summary>Replaces subscriptions when the selected conversation changes.</summary>
    private void ObserveTools()
    {
        _toolTracker?.Dispose();
        _toolTracker = null;
        _toolAnnouncement.Text = string.Empty;
        if (_isAttached && DataContext is ThreadViewModel thread)
        {
            _toolTracker = new(thread, AnnounceTool);
        }
    }

    /// <summary>Updates the dedicated region only when announcements are enabled.</summary>
    /// <param name="text">A generated label without transcript content.</param>
    private void AnnounceTool(string text)
    {
        if (ToolAnnouncements != ToolAnnouncementMode.Off && IsEffectivelyVisible)
        {
            _toolAnnouncement.Text = text;
        }
    }
}
