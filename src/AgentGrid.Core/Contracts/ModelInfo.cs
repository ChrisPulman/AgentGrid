// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a model that an installed agent offers.</summary>
/// <param name="Id">The identifier the agent accepts.</param>
/// <param name="Name">The display name.</param>
/// <param name="Description">What the model is suited to.</param>
/// <param name="IsDefault">Whether the agent's own configuration would choose this model.</param>
/// <param name="Efforts">The reasoning efforts the model accepts.</param>
internal sealed record ModelInfo(
    string Id,
    string Name,
    string Description,
    bool IsDefault,
    string[] Efforts)
{
    /// <summary>Gets the identifier of the exact model behind a short name, such as the newest model of a family, or an empty string when the agent names none.</summary>
    public string FullId { get; init; } = string.Empty;

    /// <summary>Gets the effort the agent uses by itself, or an empty string when that is not known.</summary>
    public string DefaultEffort { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the model can plan and run a whole workflow of agents for a big task.</summary>
    public bool HasUltracode { get; init; }

    /// <summary>Checks whether a saved choice means this model. The same model can have a short name in one version of an agent and its full name in another.</summary>
    /// <param name="model">The saved choice.</param>
    /// <returns>Whether it does.</returns>
    internal bool Is(string model) => Id == model || (model.Length > 0 && FullId == model);
}
