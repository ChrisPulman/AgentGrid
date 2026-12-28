// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Identifies one idempotent machine transaction.</summary>
/// <param name="Version">Protocol version.</param>
/// <param name="Id">Master transaction.</param>
/// <param name="Spec">Infrastructure selection.</param>
/// <param name="CostUsd">Approved quote.</param>
/// <param name="ValidUntil">Quote expiry.</param>
/// <param name="Deadline">Resource expiry.</param>
internal sealed record MachineProviderRequest(int Version, Guid Id, MachineProviderSpec Spec, decimal CostUsd, DateTimeOffset ValidUntil, DateTimeOffset Deadline);
