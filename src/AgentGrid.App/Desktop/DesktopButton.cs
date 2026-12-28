// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Desktop;

/// <summary>Maps a local action number to a stable automation identity.</summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name.</param>
/// <param name="Identity">The identity.</param>
internal sealed record DesktopButton(int Id, string Name, string Identity);
