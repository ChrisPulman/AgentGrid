// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Bounds GitLab API reads and requires complete pagination for merge gates.</summary>
internal sealed partial class GitLabForge
{
    /// <summary>The number of API items requested per page.</summary>
    private const int PageSize = 100;

    /// <summary>The maximum number of pages inspected for one collection.</summary>
    private const int MaximumPages = 5;

    /// <summary>The maximum response characters accepted from one command.</summary>
    private const int MaximumResponse = 4 * 1024 * 1024;

    /// <summary>Reads a bounded JSON API object through the selected CLI account.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="path">The relative API path.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The owned parsed document.</returns>
    private async Task<JsonDocument> GetAsync(ForgeTarget target, string path, CancellationToken token) =>
        Parse(await call(target, ["api", "--hostname", target.Host, "--method", "GET", path], token).ConfigureAwait(false));

    /// <summary>Reads all pages or refuses to present incomplete evidence.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="path">The collection's relative API path.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>Detached elements from every page.</returns>
    /// <exception cref="InvalidOperationException">The collection is malformed or exceeds its review budget.</exception>
    private async Task<List<JsonElement>> PagesAsync(ForgeTarget target, string path, CancellationToken token)
    {
        List<JsonElement> values = [];
        for (var page = 1; page <= MaximumPages; page++)
        {
            var separator = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
            var query = $"{path}{separator}per_page={PageSize.ToString(CultureInfo.InvariantCulture)}&page={page.ToString(CultureInfo.InvariantCulture)}";
            using var document = await GetAsync(target, query, token).ConfigureAwait(false);
            var array = document.RootElement;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > PageSize)
            {
                throw new InvalidOperationException("GitLab returned an invalid review collection.");
            }

            foreach (var item in array.EnumerateArray())
            {
                values.Add(item.Clone());
            }

            if (array.GetArrayLength() < PageSize)
            {
                return values;
            }
        }

        throw new InvalidOperationException("The GitLab review reaches the 500 item limit. Review it on GitLab before continuing.");
    }

    /// <summary>Resolves an existing branch to its current commit.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="branch">The literal branch name.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The current branch commit.</returns>
    /// <exception cref="InvalidOperationException">The branch has no name.</exception>
    private async Task<string> BranchAsync(ForgeTarget target, string branch, CancellationToken token)
    {
        if (branch.Length == 0)
        {
            throw new InvalidOperationException("Choose an existing branch.");
        }

        using var document = await GetAsync(target, $"{Project(target)}/repository/branches/{Uri.EscapeDataString(branch)}", token).ConfigureAwait(false);
        return Required(Object(document.RootElement, "commit"), "id");
    }
}
