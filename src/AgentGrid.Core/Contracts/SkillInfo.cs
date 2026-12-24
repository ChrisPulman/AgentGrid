// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a skill that is installed for an agent.</summary>
/// <param name="Name">The name that calls the skill.</param>
/// <param name="Description">What the skill is for.</param>
internal sealed record SkillInfo(string Name, string Description);
