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
    string[] Efforts);
