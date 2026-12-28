// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Generation;

/// <summary>The explicitly selected generation destination.</summary>
/// <param name="Endpoint">The complete chat completions URL.</param>
/// <param name="Model">The provider model identifier.</param>
/// <param name="TokenVariable">An optional environment variable name, never its value.</param>
internal sealed record GenerationTarget(string Endpoint, string Model, string TokenVariable);
