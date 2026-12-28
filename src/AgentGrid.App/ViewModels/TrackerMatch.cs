// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Trackers;

namespace AgentGrid.App.ViewModels;

/// <summary>A result bound to the connected board that supplied it.</summary>
/// <param name="Owner">Original editor.</param>
/// <param name="Item">Remote issue.</param>
internal sealed record TrackerMatch(TrackerBoard Owner, TrackerItem Item);
