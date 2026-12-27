// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A changed source location.</summary>
/// <param name="Path">The project-relative path.</param>
/// <param name="Line">The one-based line.</param>
internal sealed record EditorLocation(string Path, int Line);
