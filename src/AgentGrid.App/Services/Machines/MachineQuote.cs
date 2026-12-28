// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Time-limited offer for an exact task and configuration.</summary>
/// <param name="Id">Idempotency key for the entire lease.</param>
/// <param name="Spec">Reviewed configuration.</param>
/// <param name="CostUsd">Total authorized cost.</param>
/// <param name="ValidUntil">Last instant before expiry.</param>
/// <param name="Summary">Provider description for the owner.</param>
internal sealed record MachineQuote(Guid Id, MachineSpec Spec, decimal CostUsd, DateTimeOffset ValidUntil, string Summary);
