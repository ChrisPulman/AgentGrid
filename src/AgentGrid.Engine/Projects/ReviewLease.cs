// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>An immutable review of one exact branch update.</summary>
/// <param name="Branch">The same-name origin branch.</param>
/// <param name="LocalHead">The reviewed local commit.</param>
/// <param name="RemoteHead">The expected remote commit.</param>
/// <param name="Destination">A credential-free destination description.</param>
/// <param name="Summary">The destructive effects of the update.</param>
internal sealed record ReviewLease(string Branch, string LocalHead, string RemoteHead, string Destination, string Summary);
