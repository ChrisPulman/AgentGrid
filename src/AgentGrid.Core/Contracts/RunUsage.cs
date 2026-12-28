// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Reports the tokens a run has used.</summary>
/// <param name="InputTokens">The tokens read.</param>
/// <param name="OutputTokens">The tokens written.</param>
/// <param name="CachedInputTokens">The reported cache reads, or null when unavailable.</param>
internal readonly record struct RunUsage(long InputTokens, long OutputTokens, long? CachedInputTokens = null);
