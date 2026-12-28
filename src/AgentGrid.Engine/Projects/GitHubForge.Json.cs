// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Parses bounded GitHub pull request and check responses.</summary>
internal sealed partial class GitHubForge
{
    /// <summary>The review request, with bounded connections and complete merge state.</summary>
    private const string ReviewQuery = """
        query($owner:String!,$name:String!,$number:Int!){repository(owner:$owner,name:$name){pullRequest(number:$number){
          number title headRefName baseRefName url headRefOid baseRefOid isDraft isCrossRepository state
          mergeable mergeStateStatus reviewDecision viewerCanUpdate
          reviewThreads(first:100){pageInfo{hasNextPage} nodes{isResolved isOutdated path line
            comments(first:20){pageInfo{hasNextPage} nodes{body url author{login}}}}}
          commits(last:1){nodes{commit{statusCheckRollup{state contexts(first:100){pageInfo{hasNextPage} nodes{
            ... on CheckRun{name status conclusion detailsUrl title summary text}
            ... on StatusContext{context state description targetUrl}
          }}}}}}
        }}}
        """;

    /// <summary>Reads a REST pull request without losing the source repository identity.</summary>
    /// <param name="item">One REST response.</param>
    /// <returns>The source and target branches.</returns>
    private static ForgeChange ReadRestChange(JsonElement item)
    {
        var source = item.GetProperty("head");
        var target = item.GetProperty("base");
        var sourceRepository = source.GetProperty("repo");
        var fork = sourceRepository.ValueKind == JsonValueKind.Null
            || !Text(sourceRepository, "full_name").Equals(Text(target.GetProperty("repo"), "full_name"), StringComparison.OrdinalIgnoreCase);
        return new(
            item.GetProperty("number").GetInt32(),
            Text(item, "title"),
            Text(source, "ref"),
            Text(target, "ref"),
            Text(item, "html_url"),
            Text(source, "sha"),
            Flag(item, "draft"),
            fork);
    }

    /// <summary>Reads the GraphQL request identity.</summary>
    /// <param name="item">The remote pull request.</param>
    /// <returns>The reviewed change.</returns>
    private static ForgeChange ReadGraphChange(JsonElement item) => new(
        item.GetProperty("number").GetInt32(),
        Text(item, "title"),
        Text(item, "headRefName"),
        Text(item, "baseRefName"),
        Text(item, "url"),
        Text(item, "headRefOid"),
        Flag(item, "isDraft"),
        Flag(item, "isCrossRepository"));

    /// <summary>Requires a complete bounded JSON document.</summary>
    /// <param name="json">The response from the CLI.</param>
    /// <returns>The caller-owned document.</returns>
    /// <exception cref="InvalidOperationException">The remote response exceeds the inspection bound.</exception>
    private static JsonDocument Parse(string json)
    {
        if (json.Length > MaximumResponse)
        {
            throw new InvalidOperationException("The GitHub review response exceeds 2 MiB. Inspect this request on GitHub.");
        }

        return JsonDocument.Parse(json);
    }

    /// <summary>Reads an optional text field.</summary>
    /// <param name="item">The containing object.</param>
    /// <param name="name">Field name.</param>
    /// <returns>The field or an empty value.</returns>
    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>Reads a true boolean field.</summary>
    /// <param name="item">The containing object.</param>
    /// <param name="name">Field name.</param>
    /// <returns>Whether the remote field is true.</returns>
    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>Checks that a bounded connection has no omitted pages.</summary>
    /// <param name="connection">The requested connection.</param>
    /// <returns>Whether its contents are complete.</returns>
    private static bool Complete(JsonElement connection) => !Flag(connection.GetProperty("pageInfo"), "hasNextPage");
}
