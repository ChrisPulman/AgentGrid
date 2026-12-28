// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A named group of Master project identities and an optional shared branch.</summary>
/// <param name="Id">The stable group identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Projects">The Master project identities.</param>
/// <param name="Branch">The optional shared branch.</param>
internal sealed record ProjectGroup(Guid Id, string Name, Guid[] Projects, string Branch);
