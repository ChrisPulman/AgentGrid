// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a known agent that a host does not have.</summary>
/// <param name="Kind">The agent product.</param>
/// <param name="Name">The name to show.</param>
/// <param name="CanInstall">Whether the host can install it. Some products have no installer for every system.</param>
/// <param name="Page">Where its maker explains how to install it.</param>
internal sealed record AgentOffer(AgentKind Kind, string Name, bool CanInstall, string Page);
