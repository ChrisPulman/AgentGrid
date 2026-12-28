// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Desktop;

/// <summary>Identifies a window and its owning process instance.</summary>
/// <param name="Handle">The handle.</param>
/// <param name="ProcessId">The processid.</param>
/// <param name="Started">The started.</param>
/// <param name="Name">The name.</param>
/// <param name="Title">The title.</param>
internal sealed record DesktopTarget(long Handle, int ProcessId, long Started, string Name, string Title);
