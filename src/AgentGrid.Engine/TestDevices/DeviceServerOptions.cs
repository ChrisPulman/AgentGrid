// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.TestDevices;

/// <summary>Supplies isolated dependencies for device-session tests.</summary>
/// <param name="Driver">Fake platform driver.</param>
/// <param name="Allows">Owner approval check.</param>
/// <param name="IdleTimeout">Optional inactivity deadline after the ready message.</param>
/// <param name="StartupTimeout">Optional deadline for opening the device and sending the ready message.</param>
internal sealed record DeviceServerOptions(IDeviceDriver Driver, Func<bool> Allows, TimeSpan? IdleTimeout = null, TimeSpan? StartupTimeout = null);
