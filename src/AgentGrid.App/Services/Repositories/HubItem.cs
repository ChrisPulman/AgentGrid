// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>A reviewable object returned by the repository provider.</summary>
/// <param name="Id">Provider identity.</param>
/// <param name="Title">Summary.</param>
/// <param name="Detail">Description and current state.</param>
/// <param name="Url">Provider page.</param>
/// <param name="Revision">Revision checked when submitting a change.</param>
internal sealed record HubItem(string Id, string Title, string Detail, Uri Url, string Revision = "");
