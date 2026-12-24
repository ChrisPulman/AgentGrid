// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Remembers a version that did not work, so that it is not installed again and again.</summary>
/// <param name="Version">The version.</param>
/// <param name="Problem">What was wrong.</param>
/// <param name="At">When it was found out.</param>
internal sealed record UpdateFailure(string Version, string Problem, DateTimeOffset At);
