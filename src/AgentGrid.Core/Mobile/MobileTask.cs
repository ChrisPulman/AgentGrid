// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Describes a task visible in the phone inbox.</summary>
/// <param name="TaskId">Task identity.</param>
/// <param name="Title">Display title.</param>
/// <param name="Status">Live status.</param>
/// <param name="Active">Whether the task is active.</param>
/// <param name="NeedsAnswer">Whether the owner needs to respond.</param>
internal sealed record MobileTask(Guid TaskId, string Title, string Status, bool Active, bool NeedsAnswer);
