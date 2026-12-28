// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Runs an authenticated forge API command on the selected node.</summary>
/// <param name="target">Reviewed account and repository.</param>
/// <param name="arguments">Arguments passed without shell interpretation.</param>
/// <param name="token">Stops the command.</param>
/// <returns>Response text.</returns>
internal delegate Task<string> ForgeCall(ForgeTarget target, string[] arguments, CancellationToken token);
