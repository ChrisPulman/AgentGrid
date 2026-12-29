// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>A searchable addition to the current prompt.</summary>
/// <param name="Name">Visible label.</param>
/// <param name="Detail">Hint or available nodes.</param>
/// <param name="Icon">Action glyph.</param>
/// <param name="Apply">Action after removing the mention token.</param>
/// <param name="Aliases">Optional tool names across providers.</param>
internal sealed record PromptChoice(string Name, string Detail, Geometry? Icon, Action Apply, List<string>? Aliases = null)
{
    /// <summary>Describes the option for assistive technology.</summary>
    /// <returns>The label and its hint.</returns>
    public override string ToString() => $"{Name}, {Detail}";
}
