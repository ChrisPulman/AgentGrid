// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows notices in the corner of the screen. It never takes the keyboard from what the user is doing.</summary>
internal sealed partial class NoticeWindow : Window
{
    /// <summary>The most notices to show together.</summary>
    private const int MaxCount = 4;

    /// <summary>The distance to the edge of the screen.</summary>
    private const int Distance = 16;

    /// <summary>How long a notice stays that waits for nobody.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(12);

    /// <summary>The window of the program.</summary>
    private readonly Window _main;

    /// <summary>The notices, oldest first.</summary>
    private readonly ObservableCollection<Notice> _notices = [];

    /// <summary>Initializes a new instance of the <see cref="NoticeWindow"/> class.</summary>
    /// <param name="main">The window of the program.</param>
    public NoticeWindow(Window main)
    {
        InitializeComponent();
        _main = main;
        List.ItemsSource = _notices;
        SizeChanged += OnChanged;
        Opened += OnChanged;
        main.Closed += OnMainClosed;
        Closed += (_, _) => main.Closed -= OnMainClosed;
    }

    /// <summary>Adds a notice.</summary>
    /// <param name="notice">The notice.</param>
    internal void Add(Notice notice)
    {
        if (_notices.Count == MaxCount)
        {
            _notices.RemoveAt(0);
        }

        _notices.Add(notice);
        if (!notice.IsUrgent)
        {
            _ = ExpireAsync(notice);
        }
    }

    /// <summary>Takes a notice away.</summary>
    /// <param name="notice">The notice.</param>
    internal void Remove(Notice notice)
    {
        _ = _notices.Remove(notice);
        if (_notices.Count == 0)
        {
            Close();
        }
    }

    /// <summary>Shows where a notice comes from.</summary>
    /// <param name="notice">The notice.</param>
    internal void Open(Notice notice)
    {
        _main.WindowState = _main.WindowState == WindowState.Minimized ? WindowState.Normal : _main.WindowState;
        _main.Activate();
        notice.Open();
        Remove(notice);
    }

    /// <summary>Takes a notice away after a while.</summary>
    /// <param name="notice">The notice.</param>
    /// <returns>A task that ends then.</returns>
    private async Task ExpireAsync(Notice notice)
    {
        await Task.Delay(_patience);
        if (_notices.Contains(notice))
        {
            Remove(notice);
        }
    }

    /// <summary>Moves the window to the corner.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The event.</param>
    private void OnChanged(object? sender, EventArgs args)
    {
        if ((Screens.ScreenFromWindow(_main) ?? Screens.Primary) is not { } screen)
        {
            return;
        }

        var area = screen.WorkingArea;
        var size = PixelSize.FromSize(ClientSize, screen.Scaling);
        var distance = (int)(Distance * screen.Scaling);
        Position = new(area.Right - size.Width - distance, area.Bottom - size.Height - distance);
    }

    /// <summary>Closes with the program.</summary>
    /// <param name="sender">The window of the program.</param>
    /// <param name="args">The event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnMainClosed(object? sender, EventArgs args) => Close();
}
