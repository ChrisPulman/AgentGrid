// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Holds how the user wants to hear that the grid needs them.</summary>
internal sealed record NoticeSettings
{
    /// <summary>The loudest volume.</summary>
    internal const int MaxVolume = 100;

    /// <summary>The volume at the start.</summary>
    private const int UsualVolume = 60;

    /// <summary>Gets a value indicating whether a notification appears on the screen.</summary>
    public bool IsVisible { get; init; } = true;

    /// <summary>Gets a value indicating whether a sound is played.</summary>
    public bool IsAudible { get; init; } = true;

    /// <summary>Gets the volume of the sound in percent.</summary>
    public int Volume { get; init; } = UsualVolume;

    /// <summary>Gets a value indicating whether the user also wants to know that a task is done.</summary>
    public bool IncludesDone { get; init; } = true;
}
