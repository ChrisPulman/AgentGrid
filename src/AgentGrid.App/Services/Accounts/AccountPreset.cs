// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Accounts;

/// <summary>Names model and effort choices for an account owned by one installed agent.</summary>
/// <param name="Label">The name shown to the user.</param>
/// <param name="HostId">The host that owns the account.</param>
/// <param name="InstallationId">The installed agent that owns the account.</param>
/// <param name="Model">The model, or an empty string for the provider's default.</param>
/// <param name="Effort">The effort, or an empty string for the provider's default.</param>
internal sealed record AccountPreset(string Label, Guid HostId, string InstallationId, string Model, string Effort);
