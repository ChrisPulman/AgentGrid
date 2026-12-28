// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Owner-selected machine and task, frozen before quoting.</summary>
/// <param name="Provider">Trusted local provisioning executable.</param>
/// <param name="Image">Image with the node and agent installed.</param>
/// <param name="Size">Instance type.</param>
/// <param name="Region">Hosting location.</param>
/// <param name="Minutes">Maximum lease duration.</param>
/// <param name="BudgetUsd">Maximum total charge in US dollars.</param>
/// <param name="Repository">Repository to check out.</param>
/// <param name="Revision">Branch or commit.</param>
/// <param name="Agent">Agent installation on the provisioned machine.</param>
/// <param name="Prompt">Instruction delivered over the paired link.</param>
internal sealed record MachineSpec(
    string Provider,
    string Image,
    string Size,
    string Region,
    int Minutes,
    decimal BudgetUsd,
    string Repository,
    string Revision,
    string Agent,
    string Prompt);
