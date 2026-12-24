// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Distinguishes the kinds of streamed text.</summary>
internal enum OutputChannel
{
    /// <summary>The answer written for the user.</summary>
    Answer = 0,

    /// <summary>A summary of the agent's reasoning.</summary>
    Reasoning = 1,
}
