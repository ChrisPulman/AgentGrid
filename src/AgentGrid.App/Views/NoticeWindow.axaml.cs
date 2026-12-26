// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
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
        Closed += (_, _) =>
        {
            main.Closed -= OnMainClosed;
            foreach (var notice in (Notice[])[.. _notices])
            {
                Forget(notice);
            }
        };
    }

    /// <summary>Adds a notice.</summary>
    /// <param name="notice">The notice.</param>
    internal void Add(Notice notice)
    {
        if (notice.Questions is { } questions)
        {
            if (Find(questions) is not null)
            {
                // The notice that is there shows the new questions as well.
                return;
            }

            questions.PropertyChanged += OnAnswered;
        }

        if (_notices.Count == MaxCount)
        {
            Forget(_notices[0]);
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
        Forget(notice);
        if (_notices.Count == 0)
        {
            Close();
        }
    }

    /// <summary>Shows where a notice comes from.</summary>
    /// <param name="notice">The notice.</param>
    internal void Open(Notice notice)
    {
        Tray.Reveal(_main);
        notice.Open();
        Remove(notice);
    }

    /// <summary>Finds the notice with some questions.</summary>
    /// <param name="questions">The questions.</param>
    /// <returns>The notice, or <see langword="null"/> when there is none.</returns>
    private Notice? Find(QuestionDeckViewModel questions)
    {
        foreach (var notice in _notices)
        {
            if (notice.Questions == questions)
            {
                return notice;
            }
        }

        return null;
    }

    /// <summary>Takes a notice off the list.</summary>
    /// <param name="notice">The notice.</param>
    private void Forget(Notice notice)
    {
        if (notice.Questions is { } questions)
        {
            questions.PropertyChanged -= OnAnswered;
        }

        _ = _notices.Remove(notice);
    }

    /// <summary>Removes a notice once all of its questions have an answer, no matter where the user gave it.</summary>
    /// <param name="sender">The questions.</param>
    /// <param name="args">What has changed.</param>
    private void OnAnswered(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is QuestionDeckViewModel { HasQuestions: false } questions && Find(questions) is { } notice)
        {
            Remove(notice);
        }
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
