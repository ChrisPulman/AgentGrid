// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Reaches the user while they do something else.</summary>
internal interface INotifier
{
    /// <summary>Gets a value indicating whether the user looks at the window of the program.</summary>
    bool IsWatched { get; }

    /// <summary>Shows a notice above all windows.</summary>
    /// <param name="notice">The notice.</param>
    void Show(Notice notice);

    /// <summary>Plays the sound.</summary>
    /// <param name="volume">The volume in percent.</param>
    void Play(int volume);
}
