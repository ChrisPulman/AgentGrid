// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Coordinates the two independently pinned sidebars.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Space for the task list and its actions.</summary>
    private const double TaskMinimum = 240;

    /// <summary>Space for all four details tabs and the pin.</summary>
    private const double DetailsMinimum = 330;

    /// <summary>Space reserved for the task and composer.</summary>
    private const double CenterMinimum = 320;

    /// <summary>Opens a specific tab from the compact rail.</summary>
    /// <param name="sender">The rail button.</param>
    /// <param name="args">Click event.</param>
    internal void OnDetailsTab(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || DataContext is not MainViewModel main)
        {
            return;
        }

        Tabs.SelectedIndex = int.Parse(tag, CultureInfo.InvariantCulture);
        main.RightPanel.Open();
    }

    /// <summary>Connects resize handles once, independently of the selected task.</summary>
    private void InitializeSidebars()
    {
        ConnectGrip(LeftGrip, Side, left: true);
        ConnectGrip(RightGrip, RightSide, left: false);
        SizeChanged += (_, _) => FitSidebars();
        DataContextChanged += (_, _) => FitSidebars();
        Side.PropertyChanged += OnSidebarMode;
        RightSide.PropertyChanged += OnSidebarMode;
    }

    /// <summary>Reclaims space when a sidebar changes pin state.</summary>
    /// <param name="sender">Changed sidebar.</param>
    /// <param name="change">Property update.</param>
    private void OnSidebarMode(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == SplitView.DisplayModeProperty)
        {
            FitSidebars();
        }
    }

    /// <summary>Fits both preferences without overwriting them when the window shrinks.</summary>
    private void FitSidebars()
    {
        if (DataContext is not MainViewModel main || ClientSize.Width < MinWidth)
        {
            return;
        }

        var room = ClientSize.Width - CenterMinimum;
        var left = Math.Max(TaskMinimum, main.Panel.Width);
        var right = Math.Max(DetailsMinimum, main.RightPanel.Width);
        if (main.Panel.IsPinned && main.RightPanel.IsPinned && left + right > room)
        {
            var spare = Math.Max(0, room - TaskMinimum - DetailsMinimum);
            var extra = left + right - TaskMinimum - DetailsMinimum;
            left = TaskMinimum + Math.Floor(spare * (left - TaskMinimum) / Math.Max(1, extra));
            right = Math.Max(DetailsMinimum, room - left);
        }

        Side.OpenPaneLength = main.Panel.IsPinned ? Math.Min(left, room - RightSide.CompactPaneLength) : left;
        RightSide.OpenPaneLength = main.RightPanel.IsPinned ? Math.Min(right, room - Side.CompactPaneLength) : right;
        if (!main.Panel.IsPinned)
        {
            Side.OpenPaneLength = Math.Min(left, Limit(left: true));
        }

        if (!main.RightPanel.IsPinned)
        {
            RightSide.OpenPaneLength = Math.Min(right, Limit(left: false));
        }
    }

    /// <summary>Bounds a drag by the other sidebar and the central workspace.</summary>
    /// <param name="left">Whether the task panel is being resized.</param>
    /// <returns>Maximum width.</returns>
    private double Limit(bool left)
    {
        var other = left ? RightSide : Side;
        var used = other.DisplayMode == SplitViewDisplayMode.CompactInline ? other.OpenPaneLength : other.CompactPaneLength;
        return Math.Max(left ? TaskMinimum : DetailsMinimum, ClientSize.Width - CenterMinimum - used);
    }

    /// <summary>Tracks movement in window coordinates and saves only the final width.</summary>
    /// <param name="grip">The drag handle.</param>
    /// <param name="side">The associated sidebar.</param>
    /// <param name="left">Whether to grow toward the right.</param>
    private void ConnectGrip(Thumb grip, SplitView side, bool left)
    {
        var initial = 0D;
        var minimum = left ? TaskMinimum : DetailsMinimum;
        var origin = 0D;
        var pointer = 0D;

        // The grip moves during layout. Its local delta can include an unfinished layout or animation.
        grip.AddHandler(PointerPressedEvent, (_, args) => origin = args.GetPosition(this).X, RoutingStrategies.Tunnel);
        grip.AddHandler(PointerMovedEvent, (_, args) => pointer = args.GetPosition(this).X, RoutingStrategies.Tunnel);
        grip.DragStarted += (_, _) => initial = side.OpenPaneLength;
        grip.DragDelta += (_, _) =>
        {
            var distance = left ? pointer - origin : origin - pointer;
            side.OpenPaneLength = Math.Clamp(initial + distance, minimum, Limit(left));
        };
        grip.DragCompleted += (_, _) =>
        {
            if (DataContext is MainViewModel main && Math.Abs(initial - side.OpenPaneLength) >= 1)
            {
                (left ? main.Panel : main.RightPanel).Resize(side.OpenPaneLength);
            }
        };
    }
}
