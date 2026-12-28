// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Available devices on one host.</summary>
/// <param name="Targets">Authorized devices.</param>
/// <param name="Notice">Prerequisite guidance.</param>
internal sealed record DeviceInventory(DeviceTarget[] Targets, string Notice);
