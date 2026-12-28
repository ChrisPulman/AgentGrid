// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Access to one leased machine.</summary>
/// <param name="Alias">OpenSSH alias with a verified host key.</param>
/// <param name="Checkout">Absolute native project directory.</param>
internal sealed record MachineTarget(string Alias, string Checkout);
