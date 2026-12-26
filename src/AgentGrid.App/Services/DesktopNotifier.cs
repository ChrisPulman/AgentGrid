// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Views;
using Avalonia.Controls;

namespace AgentGrid.App.Services;

/// <summary>Shows notices in a small window above all others and lets the taskbar flash.</summary>
/// <param name="window">The window of the program.</param>
/// <param name="player">Plays the sound.</param>
internal sealed class DesktopNotifier(Window window, SoundPlayer player) : INotifier
{
    /// <summary>The window with the notices, which exists while there are some.</summary>
    private NoticeWindow? _notices;

    /// <inheritdoc/>
    public bool IsWatched => window is { IsVisible: true, IsActive: true, WindowState: not WindowState.Minimized };

    /// <inheritdoc/>
    public void Show(Notice notice)
    {
        if (_notices is null)
        {
            _notices = new(window);
            _notices.Closed += (_, _) => _notices = null;
            _notices.Show();
        }

        _notices.Add(notice);
        if (OperatingSystem.IsWindows() && !IsWatched)
        {
            TaskbarFlash.Start(window);
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Play(int volume) => player.Play(volume);
}
