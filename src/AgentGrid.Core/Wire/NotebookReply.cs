// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Reports bounded plain-text output for one owned notebook execution.</summary>
internal sealed record NotebookReply
{
    /// <summary>Gets whether startup or the requested cell is still executing.</summary>
    public bool Running { get; init; }

    /// <summary>Gets an authorization, lifecycle or transport failure.</summary>
    public string Error { get; init; } = string.Empty;

    /// <summary>Gets bounded plain-text cell output without active notebook markup.</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary>Gets the kernel's execution count.</summary>
    public int Count { get; init; }

    /// <summary>Gets whether the cell reported an execution error.</summary>
    public bool Failed { get; init; }
}
