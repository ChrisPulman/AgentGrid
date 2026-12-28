// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Generation;

/// <summary>An immutable destination and the exact JSON reviewed before sending.</summary>
/// <param name="Target">The reviewed destination.</param>
/// <param name="Json">The exact UTF-8 request body represented as text.</param>
internal sealed record GenerationRequest(GenerationTarget Target, string Json);
