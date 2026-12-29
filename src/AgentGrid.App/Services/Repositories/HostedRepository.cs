// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>A canonical repository and the signed-in identity used to find it.</summary>
/// <param name="Provider">GitHub or Azure DevOps.</param>
/// <param name="Organization">Repository owner or Azure organization.</param>
/// <param name="Project">Azure project, empty for GitHub.</param>
/// <param name="Name">Repository name.</param>
/// <param name="Account">Verified CLI account.</param>
/// <param name="Url">Canonical HTTPS repository address.</param>
internal sealed record HostedRepository(string Provider, string Organization, string Project, string Name, string Account, Uri Url);
