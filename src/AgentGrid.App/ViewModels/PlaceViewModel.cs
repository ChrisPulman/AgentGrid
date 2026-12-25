// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Shows where a project is on one host.</summary>
/// <param name="HostId">The host.</param>
/// <param name="HostName">The name of the host.</param>
/// <param name="Path">The folder.</param>
internal sealed record PlaceViewModel(Guid HostId, string HostName, string Path)
{
    /// <summary>Gets the text to show.</summary>
    public string Text => $"{HostName}: {Path}";

    /// <summary>Describes it for a screen reader.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => Text;
}
