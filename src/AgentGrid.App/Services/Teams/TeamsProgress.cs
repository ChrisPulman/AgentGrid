// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>Current public task state.</summary>
/// <param name="Status">Short progress description.</param>
/// <param name="Finished">Whether the task has ended.</param>
/// <param name="Answer">Final result.</param>
/// <param name="Workers">Active worker assignments.</param>
/// <param name="ApprovalId">Pending permission identity.</param>
/// <param name="ApprovalDetail">Description of the requested action.</param>
internal sealed record TeamsProgress(string Status, bool Finished, string Answer, TeamsWorker[] Workers, string ApprovalId = "", string ApprovalDetail = "");
