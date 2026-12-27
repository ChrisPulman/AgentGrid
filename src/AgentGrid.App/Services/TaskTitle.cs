// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Is the name that the user gave to a task.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Title">The name.</param>
internal sealed record TaskTitle(Guid TaskId, string Title);
