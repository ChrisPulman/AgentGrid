// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Hosting;

/// <summary>The outcome of a call.</summary>
/// <param name="Problem">Why it failed, or an empty string.</param>
/// <param name="Answer">The answer.</param>
internal sealed record CallReply(string Problem, byte[] Answer);
