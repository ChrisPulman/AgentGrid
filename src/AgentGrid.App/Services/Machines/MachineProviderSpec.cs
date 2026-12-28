// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Describes infrastructure without giving the command a task prompt or provider credentials.</summary>
/// <param name="Image">Machine image.</param>
/// <param name="Size">Machine size.</param>
/// <param name="Region">Hosting location.</param>
/// <param name="Minutes">Approved lifetime.</param>
/// <param name="BudgetUsd">Maximum total charge.</param>
/// <param name="Repository">Repository URL without credentials.</param>
/// <param name="Revision">Git revision.</param>
internal sealed record MachineProviderSpec(string Image, string Size, string Region, int Minutes, decimal BudgetUsd, string Repository, string Revision);
