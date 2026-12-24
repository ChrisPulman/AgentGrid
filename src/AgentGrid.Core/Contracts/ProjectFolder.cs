// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Says where a project is on one host.</summary>
/// <param name="HostId">The host.</param>
/// <param name="Path">The folder on that host.</param>
internal sealed record ProjectFolder(Guid HostId, string Path);
