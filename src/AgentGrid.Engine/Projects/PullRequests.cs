// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Projects;

/// <summary>Works with pull requests through the GitHub command line, which has its own sign-in on each host.</summary>
internal static class PullRequests
{
    /// <summary>The fields to ask for.</summary>
    private const string Fields = "number,title,headRefName,baseRefName,url,isDraft,mergeable,statusCheckRollup";

    /// <summary>Lists the open pull requests.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The pull requests.</returns>
    internal static async Task<PullRequest[]> ListAsync(string root, CancellationToken cancellationToken) =>
        Parse(Encoding.UTF8.GetBytes(await Git.RunGitHubAsync(root, ["pr", "list", "--limit", "50", "--json", Fields], cancellationToken).ConfigureAwait(false)));

    /// <summary>Opens a pull request for the current branch.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="command">The title, the description and the target.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The address of its page.</returns>
    internal static async Task<string> CreateAsync(string root, ProjectCommand command, CancellationToken cancellationToken)
    {
        _ = await Git.ReadAsync(root, ["push", "--set-upstream", "origin", "HEAD"], cancellationToken).ConfigureAwait(false);
        string[] target = command.Target.Length > 0 ? ["--base", command.Target] : [];
        return (await Git.RunGitHubAsync(root, ["pr", "create", "--title", command.Name, "--body", command.Text, .. target], cancellationToken).ConfigureAwait(false)).Trim();
    }

    /// <summary>Switches to the branch of a pull request.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="number">The pull request.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the command wrote.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static Task<string> CheckOutAsync(string root, int number, CancellationToken cancellationToken) =>
        Git.RunGitHubAsync(root, ["pr", "checkout", number.ToString(CultureInfo.InvariantCulture)], cancellationToken);

    /// <summary>Merges a pull request.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="number">The pull request.</param>
    /// <param name="method">How to merge: <c>squash</c>, <c>rebase</c> or anything else for a merge commit.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the command wrote.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static Task<string> MergeAsync(string root, int number, string method, CancellationToken cancellationToken) =>
        Git.RunGitHubAsync(root, ["pr", "merge", number.ToString(CultureInfo.InvariantCulture), method switch { "squash" => "--squash", "rebase" => "--rebase", _ => "--merge" }], cancellationToken);

    /// <summary>Parses a list of pull requests.</summary>
    /// <param name="json">The list.</param>
    /// <returns>The pull requests.</returns>
    internal static PullRequest[] Parse(ReadOnlySpan<byte> json)
    {
        var items = new List<PullRequest>();
        var list = new JsonCursor(json);
        while (list.MoveNext(out var item))
        {
            items.Add(new(
                (int)item["number"u8].GetInt64(),
                item["title"u8].GetString(),
                item["headRefName"u8].GetString(),
                item["baseRefName"u8].GetString(),
                item["url"u8].GetString(),
                SumUp(item["statusCheckRollup"u8]),
                item["mergeable"u8].Is("CONFLICTING"u8),
                item["isDraft"u8].Token == System.Text.Json.JsonTokenType.True));
        }

        return [.. items];
    }

    /// <summary>Sums up checks.</summary>
    /// <param name="checks">The checks.</param>
    /// <returns>The worst state.</returns>
    private static CheckState SumUp(JsonCursor checks)
    {
        var state = CheckState.None;
        while (checks.MoveNext(out var check))
        {
            var one = ReadCheck(check);
            if (one == CheckState.Failed)
            {
                return one;
            }

            state = state == CheckState.Pending ? state : one;
        }

        return state;
    }

    /// <summary>Reads one check. GitHub has two kinds, with different names for the same thing.</summary>
    /// <param name="check">The check.</param>
    /// <returns>Its state.</returns>
    private static CheckState ReadCheck(JsonCursor check)
    {
        var result = check["state"u8].GetString();
        result = result.Length > 0 ? result : check["conclusion"u8].GetString();
        return result switch
        {
            "" or "PENDING" or "EXPECTED" => CheckState.Pending,
            "SUCCESS" or "NEUTRAL" or "SKIPPED" => CheckState.Passed,
            _ => CheckState.Failed,
        };
    }
}
