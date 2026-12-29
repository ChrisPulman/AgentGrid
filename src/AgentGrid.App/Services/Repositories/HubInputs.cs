// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>The exact inputs reviewed before the user confirms a change.</summary>
/// <param name="First">Primary value.</param>
/// <param name="Second">Second value or description.</param>
/// <param name="Third">Additional value.</param>
internal sealed record HubInputs(string First, string Second, string Third);
