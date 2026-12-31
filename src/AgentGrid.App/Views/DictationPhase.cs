// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>Determines the controls and lifetime of the floating dictation notice.</summary>
internal enum DictationPhase
{
    /// <summary>The recognizer and audio input are starting.</summary>
    Checking = 0,

    /// <summary>Samples have arrived and the user can stop or discard.</summary>
    Recording = 1,

    /// <summary>The recognizer requires configuration.</summary>
    Setup = 2,

    /// <summary>A temporary failure notice.</summary>
    Error = 3,
}
