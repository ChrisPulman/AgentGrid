// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Settings;

/// <summary>Describes an agent of the public registry for the Agent Client Protocol.</summary>
/// <param name="Id">Its name in the registry.</param>
/// <param name="Kind">The product, when AgentGrid knows it.</param>
/// <param name="Name">Its name for people.</param>
/// <param name="Description">What it is.</param>
/// <param name="Website">Where to read more and get it.</param>
/// <param name="Program">The program to start. For a package that is npx or uvx.</param>
/// <param name="Package">The package with its version, or an empty string for a program that has to be installed.</param>
/// <param name="Arguments">The arguments of the agent.</param>
/// <param name="Environment">The variables it needs.</param>
internal sealed record RegistryAgent(
    string Id,
    AgentKind Kind,
    string Name,
    string Description,
    string Website,
    string Program,
    string Package,
    string[] Arguments,
    Dictionary<string, string> Environment)
{
    /// <summary>Checks whether the agent fits a search.</summary>
    /// <param name="text">The search, or an empty string.</param>
    /// <returns>Whether it fits.</returns>
    internal bool Fits(string text) =>
        Name.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Id.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Description.Contains(text, StringComparison.OrdinalIgnoreCase);
}
