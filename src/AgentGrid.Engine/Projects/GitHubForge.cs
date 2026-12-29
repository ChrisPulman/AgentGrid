// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Reads GitHub reviews and performs explicit writes under the selected CLI account.</summary>
/// <param name="call">The host-bound CLI transport.</param>
internal sealed partial class GitHubForge(ForgeCall call) : IForgeAdapter
{
    /// <summary>The maximum items in each REST page.</summary>
    private const int PageSize = 100;

    /// <summary>The maximum open requests loaded in one inspection.</summary>
    private const int MaximumPages = 5;

    /// <summary>The maximum decoded response characters.</summary>
    private const int MaximumResponse = 2 * 1024 * 1024;

    /// <inheritdoc/>
    public async Task<ForgeChange[]> ListAsync(ForgeTarget target, CancellationToken token)
    {
        List<ForgeChange> changes = [];
        for (var page = 1; page <= MaximumPages; page++)
        {
            var endpoint = $"repos/{target.Repository}/pulls?state=open&per_page={PageSize}&page={page}";
            using var document = Parse(await ApiAsync(target, endpoint, [], token).ConfigureAwait(false));
            var items = document.RootElement;
            foreach (var item in items.EnumerateArray())
            {
                changes.Add(ReadRestChange(item));
            }

            if (items.GetArrayLength() < PageSize)
            {
                return [.. changes];
            }
        }

        throw new InvalidOperationException("More than 500 open pull requests. Narrow the repository review on GitHub.");
    }

    /// <inheritdoc/>
    public async Task<ForgeReview> ReadAsync(ForgeTarget target, int number, CancellationToken token)
    {
        var names = target.Repository.Split('/');
        var arguments = new[]
        {
            "api", "--hostname", target.Host, "graphql", "-f", $"query={ReviewQuery}",
            "-f", $"owner={names[0]}", "-f", $"name={names[1]}", "-F", $"number={number.ToString(CultureInfo.InvariantCulture)}",
        };
        using var document = Parse(await call(target, arguments, token).ConfigureAwait(false));
        var root = document.RootElement;
        if (root.TryGetProperty("errors", out _))
        {
            throw new InvalidOperationException("GitHub could not return the complete review. Refresh or check account permissions.");
        }

        var item = root.GetProperty("data").GetProperty("repository").GetProperty("pullRequest");
        var change = ReadGraphChange(item);
        List<ForgeSignal> signals = [];
        var complete = ReadThreads(item.GetProperty("reviewThreads"), signals);
        complete &= ReadChecks(item.GetProperty("commits"), signals);
        var gate = ReadGate(item, complete, signals);
        return new(change, Text(item, "baseRefOid"), gate, [.. signals]);
    }

    /// <inheritdoc/>
    public async Task<string> PublishAsync(ForgeTarget target, string branch, string head, string basis, string title, string body, CancellationToken token)
    {
        GitAttribution.Validate(title);
        GitAttribution.Validate(body);
        using var source = Parse(await ApiAsync(target, $"repos/{target.Repository}/git/ref/heads/{Uri.EscapeDataString(branch)}", [], token).ConfigureAwait(false));
        if (Text(source.RootElement.GetProperty("object"), "sha") != head)
        {
            throw new InvalidOperationException("The published branch changed. Review it before opening the pull request.");
        }

        string[] fields = ["--method", "POST", "-f", $"head={branch}", "-f", $"base={basis}", "-f", $"title={title}", "-f", $"body={body}"];
        using var created = Parse(await ApiAsync(target, $"repos/{target.Repository}/pulls", fields, token).ConfigureAwait(false));
        return Text(created.RootElement, "html_url");
    }

    /// <inheritdoc/>
    public async Task MergeAsync(ForgeTarget target, ForgeReview review, string method, CancellationToken token)
    {
        GitAttribution.Validate(review.Change.Title);
        if (review.Gate.Length != 0 || review.Change.Draft)
        {
            throw new InvalidOperationException("The pull request is blocked. Refresh and review its merge requirements.");
        }

        if (method is not ("merge" or "squash" or "rebase"))
        {
            throw new InvalidOperationException("Choose merge, squash or rebase.");
        }

        var endpoint = $"repos/{target.Repository}/pulls/{review.Change.Number.ToString(CultureInfo.InvariantCulture)}/merge";
        string[] fields =
        [
            "--method", "PUT", "-f", $"sha={review.Change.Head}", "-f", $"merge_method={method}",
            "-f", $"commit_title={review.Change.Title}", "-f", $"commit_message=Merge pull request #{review.Change.Number.ToString(CultureInfo.InvariantCulture)}.",
        ];
        using var result = Parse(await ApiAsync(target, endpoint, fields, token).ConfigureAwait(false));
        if (!Flag(result.RootElement, "merged"))
        {
            throw new InvalidOperationException("GitHub did not merge the reviewed commit. Refresh the pull request.");
        }
    }

    /// <summary>Runs one explicitly host-bound API request.</summary>
    /// <param name="target">Selected account and repository.</param>
    /// <param name="endpoint">Relative API route.</param>
    /// <param name="arguments">Additional CLI fields.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>The bounded JSON response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<string> ApiAsync(ForgeTarget target, string endpoint, string[] arguments, CancellationToken token) =>
        call(target, ["api", "--hostname", target.Host, endpoint, .. arguments], token);
}
