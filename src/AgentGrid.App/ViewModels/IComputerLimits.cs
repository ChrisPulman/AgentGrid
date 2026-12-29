// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits the same scheduling and permission limits for a computer owner or a connected Master.</summary>
internal interface IComputerLimits
{
    /// <summary>Gets or sets the simultaneous agent limit.</summary>
    decimal? MaxAgents { get; set; }

    /// <summary>Gets or sets the processor load threshold.</summary>
    decimal? MaxProcessor { get; set; }

    /// <summary>Gets or sets the free memory target in MiB.</summary>
    decimal? ReserveMemory { get; set; }

    /// <summary>Gets or sets the estimated memory per agent in MiB.</summary>
    decimal? AgentMemory { get; set; }

    /// <summary>Gets or sets the permission ceiling.</summary>
    PermissionLevel MaxPermission { get; set; }
}
