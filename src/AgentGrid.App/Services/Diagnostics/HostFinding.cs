// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Diagnostics;

/// <summary>A redacted observation and the exact dry-run repair it permits.</summary>
/// <param name="Summary">Fixed health statements.</param>
/// <param name="Plan">The human-readable dry-run.</param>
/// <param name="CanApply">Whether an explicitly approved repair is available.</param>
/// <param name="ActionKey">A classified state token for immediate revalidation.</param>
internal sealed record HostFinding(string Summary, string Plan, bool CanApply, string ActionKey);
