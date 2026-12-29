// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>A named provider operation with up to three labelled inputs.</summary>
/// <param name="Name">Action label.</param>
/// <param name="First">First input label.</param>
/// <param name="Second">Second input label.</param>
/// <param name="Third">Third input label.</param>
/// <param name="NeedsItem">Whether the action requires a selected item.</param>
internal sealed record HubAction(string Name, string First = "", string Second = "", string Third = "", bool NeedsItem = true);
