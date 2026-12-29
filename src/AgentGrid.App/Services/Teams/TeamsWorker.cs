// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>Live worker selection.</summary>
/// <param name="Lane">Assignment number.</param>
/// <param name="Label">Worker caption.</param>
internal sealed record TeamsWorker(int Lane, string Label);
