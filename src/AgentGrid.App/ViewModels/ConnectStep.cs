// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Names the steps that connect two computers.</summary>
internal enum ConnectStep
{
    /// <summary>What this computer is for.</summary>
    Role = 0,

    /// <summary>Which network the computers share.</summary>
    Network = 1,

    /// <summary>Installs the private network and signs in to it.</summary>
    Tailscale = 2,

    /// <summary>Exchanges the pairing code.</summary>
    Code = 3,
}
