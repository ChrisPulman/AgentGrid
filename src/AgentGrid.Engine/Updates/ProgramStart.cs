// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Says how a program goes on after it has looked at its own update.</summary>
internal enum ProgramStart
{
    /// <summary>There is nothing to do.</summary>
    Normal = 0,

    /// <summary>This version is new here and has to prove itself.</summary>
    Trial = 1,

    /// <summary>The files have changed, so the program has to start again.</summary>
    Restart = 2,
}
