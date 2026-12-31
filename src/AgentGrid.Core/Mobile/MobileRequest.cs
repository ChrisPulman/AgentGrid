// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Requests one scoped operation.</summary>
/// <param name="Action">Operation name.</param>
internal sealed record MobileRequest(string Action)
{
    /// <summary>Gets task identity.</summary>
    public Guid TaskId { get; init; }

    /// <summary>Gets whether this conversation refresh can omit the workspace file scan.</summary>
    public bool SkipFiles { get; init; }

    /// <summary>Gets the stable delivery key.</summary>
    public Guid OrderId { get; init; }

    /// <summary>Gets body of the message.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the changed file.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>Gets approval revision.</summary>
    public string Revision { get; init; } = string.Empty;

    /// <summary>Gets the ordered answers.</summary>
    public string[] Answers { get; init; } = [];

    /// <summary>Gets a value indicating whether to approve.</summary>
    public bool Allow { get; init; }

    /// <summary>Gets the notification service.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>Gets the private push destination.</summary>
    public string PushToken { get; init; } = string.Empty;
}
