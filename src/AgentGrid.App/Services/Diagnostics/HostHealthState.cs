// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Diagnostics;

/// <summary>Contains only classified health facts, never host or provider text.</summary>
/// <param name="IsLocal">Whether this is the controller's own host.</param>
/// <param name="IsOnline">Whether a connection is open.</param>
/// <param name="IsBusy">Whether work is active or queued.</param>
/// <param name="IsSearching">Whether discovery is active.</param>
/// <param name="HasPressure">Whether resources are constrained.</param>
/// <param name="IsOutdated">Whether a newer host version is known.</param>
/// <param name="HasUpdate">Whether a host update has a nonempty state.</param>
/// <param name="HasProviders">Whether any providers are known.</param>
/// <param name="HasUnready">Whether any provider is unusable.</param>
/// <param name="HasLimitedAccount">Whether an account is limited.</param>
/// <param name="HasUnknownAccount">Whether any account state is unverified.</param>
/// <param name="HasProviderUpdate">Whether a newer provider version is known.</param>
internal sealed record HostHealthState(
    bool IsLocal,
    bool IsOnline,
    bool IsBusy,
    bool IsSearching,
    bool HasPressure,
    bool IsOutdated,
    bool HasUpdate,
    bool HasProviders,
    bool HasUnready,
    bool HasLimitedAccount,
    bool HasUnknownAccount,
    bool HasProviderUpdate);
