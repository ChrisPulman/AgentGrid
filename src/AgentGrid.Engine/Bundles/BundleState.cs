// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Bundles;

/// <summary>The locally approved revisions for one project bundle.</summary>
/// <param name="Current">The approved revision.</param>
/// <param name="Previous">The retained prior revision.</param>
/// <param name="Enabled">Whether future runs load the plugin.</param>
internal sealed record BundleState(string Current, string Previous, bool Enabled);
