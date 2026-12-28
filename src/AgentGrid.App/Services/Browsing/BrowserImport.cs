// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Browsing;

/// <summary>The inert, owner-reviewable import payload.</summary>
/// <param name="Bookmarks">The clean bookmark addresses.</param>
/// <param name="Width">The viewport width.</param>
/// <param name="Height">The viewport height.</param>
internal sealed record BrowserImport(string[] Bookmarks, int Width, int Height);
