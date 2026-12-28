// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Identifies a configurable workspace keyboard command.</summary>
internal enum ShortcutCommand
{
    /// <summary>Opens the workspace file picker.</summary>
    QuickOpen = 0,
    /// <summary>Focuses the left workspace group.</summary>
    FocusLeft = 1,
    /// <summary>Focuses the right workspace group.</summary>
    FocusRight = 2,
    /// <summary>Moves a tab to the left group.</summary>
    MoveLeft = 3,
    /// <summary>Moves a tab to the right group.</summary>
    MoveRight = 4,
    /// <summary>Focuses the composer.</summary>
    FocusComposer = 5,
    /// <summary>Focuses the task list.</summary>
    FocusTasks = 6,
    /// <summary>Focuses the thread.</summary>
    FocusThread = 7,
    /// <summary>Focuses task details.</summary>
    FocusDetails = 8,
    /// <summary>Focuses the next region.</summary>
    NextRegion = 9,
    /// <summary>Focuses the previous region.</summary>
    PreviousRegion = 10,
    /// <summary>Opens preferences.</summary>
    Preferences = 11,
    /// <summary>Creates a task.</summary>
    NewTask = 12,
    /// <summary>Toggles the workspace panel.</summary>
    TogglePanel = 13,
}
