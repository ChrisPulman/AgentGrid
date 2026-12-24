// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is the regular sign of life of a run.</summary>
/// <param name="ElapsedSeconds">How long the agent has worked.</param>
/// <param name="SilentSeconds">How long ago the agent last reported something.</param>
internal readonly record struct RunProgress(int ElapsedSeconds, int SilentSeconds);
