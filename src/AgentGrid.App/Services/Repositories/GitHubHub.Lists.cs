// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Reads repository resources from GitHub.</summary>
internal static partial class GitHubHub
{
    /// <summary>The collection in a GraphQL connection.</summary>
    private const string NodesField = "nodes";

    /// <summary>Requests issues independently so pull requests do not consume the page.</summary>
    private const string IssueQuery = """
        query($owner:String!,$name:String!){repository(owner:$owner,name:$name){
          issues(first:100,orderBy:{field:CREATED_AT,direction:DESC}){
            nodes{number title state body url updatedAt}
          }
        }}
        """;

    /// <summary>The discussion listing query.</summary>
    private const string DiscussionQuery = """
        query($owner:String!,$name:String!){repository(owner:$owner,name:$name){
          discussions(first:100,orderBy:{field:UPDATED_AT,direction:DESC}){
            nodes{id title body url closed category{name}}
          }
          discussionCategories(first:100){nodes{id name}}
        }}
        """;

    /// <summary>Maps the issue connection to the same account-bound details as pull requests.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="response">The provider response.</param>
    /// <returns>Issues with their current revision.</returns>
    /// <exception cref="InvalidOperationException">The issue connection was missing.</exception>
    internal static IReadOnlyList<HubItem> IssueItems(HostedRepository repository, JsonNode? response)
    {
        if (response?["data"]?[nameof(repository)]?["issues"]?[NodesField] is not JsonArray rows)
        {
            throw new InvalidOperationException("GitHub did not return a list of issues.");
        }

        var result = new List<HubItem>(rows.Count);
        foreach (var row in rows)
        {
            var detail = $"{Text(row, StateField)}\n{Text(row, BodyField)}";
            result.Add(new(Text(row, "number"), Text(row, TitleField), detail, Link(row, repository), Text(row, "updatedAt")));
        }

        return result;
    }

    /// <summary>Reads wiki metadata.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The wiki entry.</returns>
    private static async Task<IReadOnlyList<HubItem>> WikiAsync(HostedRepository repository, CancellationToken token)
    {
        var metadata = await ApiAsync(RepositoryPath(repository), GetMethod, null, token);
        var detail = metadata?["has_wiki"]?.GetValue<bool>() == true ? "Enabled · create or edit pages in the browser" : "Disabled";
        return [new("wiki", "Repository wiki", detail, new($"{repository.Url.AbsoluteUri.TrimEnd('/')}/wiki"))];
    }

    /// <summary>Reads discussions and available category identifiers.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The discussion snapshot.</returns>
    private static async Task<IReadOnlyList<HubItem>> DiscussionsAsync(HostedRepository repository, CancellationToken token)
    {
        var response = await GraphAsync(DiscussionQuery, new() { ["owner"] = repository.Organization, ["name"] = repository.Name }, token);
        var data = response?["data"]?[nameof(repository)];
        var result = new List<HubItem>();
        foreach (var row in Rows(data?["discussions"]?[NodesField]))
        {
            result.Add(DiscussionItem(row, repository));
        }

        foreach (var row in Rows(data?["discussionCategories"]?[NodesField]))
        {
            result.Add(new(
                $"category:{Text(row, "id")}",
                $"Category: {Text(row, "name")}",
                $"Use category ID when creating a discussion: {Text(row, "id")}",
                repository.Url));
        }

        return result;
    }

    /// <summary>Builds a discussion snapshot.</summary>
    /// <param name="row">The API row.</param>
    /// <param name="repository">The repository.</param>
    /// <returns>The discussion.</returns>
    private static HubItem DiscussionItem(JsonNode? row, HostedRepository repository)
    {
        var state = row?["closed"]?.GetValue<bool>() == true ? "Closed" : "Open";
        var detail = $"{state} · {Text(row?["category"], "name")}\n{Text(row, BodyField)}";
        return new(Text(row, "id"), Text(row, TitleField), detail, Link(row, repository), Text(row, "id"));
    }

    /// <summary>Reads workflows and recent runs.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The workflow snapshot.</returns>
    private static async Task<IReadOnlyList<HubItem>> WorkflowsAsync(HostedRepository repository, CancellationToken token)
    {
        var path = RepositoryPath(repository);
        var workflows = await ApiAsync($"{path}/actions/workflows?per_page=100", GetMethod, null, token);
        var runs = await ApiAsync($"{path}/actions/runs?per_page=100", GetMethod, null, token);
        var result = new List<HubItem>();
        foreach (var row in Rows(workflows?[nameof(workflows)]))
        {
            result.Add(new($"workflow:{Text(row, "id")}", Text(row, "name"), $"{Text(row, StateField)} · {Text(row, nameof(path))}", Link(row, repository)));
        }

        foreach (var row in Rows(runs?["workflow_runs"]))
        {
            var detail = $"{Text(row, "status")} · {Text(row, "conclusion")} · {Text(row, "head_branch")}";
            result.Add(new($"run:{Text(row, "id")}", Text(row, "display_title"), detail, Link(row, repository)));
        }

        return result;
    }

    /// <summary>Reads Copilot coding agent tasks.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The task snapshot.</returns>
    private static async Task<IReadOnlyList<HubItem>> AgentsAsync(HostedRepository repository, CancellationToken token)
    {
        var tasks = await ApiAsync($"agents/{RepositoryPath(repository)}/tasks?per_page=100", GetMethod, null, token);
        var result = new List<HubItem>();
        foreach (var row in Rows(tasks is JsonArray ? tasks : tasks?[nameof(tasks)]))
        {
            result.Add(new($"task:{Text(row, "id")}", Text(row, "prompt"), $"Copilot · {Text(row, StateField)}", Link(row, repository)));
        }

        return result;
    }

    /// <summary>Reads registered self-hosted runners.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The runner snapshot.</returns>
    private static async Task<IReadOnlyList<HubItem>> RunnersAsync(HostedRepository repository, CancellationToken token)
    {
        var runners = await ApiAsync($"{RepositoryPath(repository)}/actions/runners?per_page=100", GetMethod, null, token);
        var result = new List<HubItem>();
        foreach (var row in Rows(runners?[nameof(runners)]))
        {
            var detail = $"{Text(row, "status")} · {Text(row, "os")} · busy: {Text(row, "busy")}";
            result.Add(new($"runner:{Text(row, "id")}", Text(row, "name"), detail, new($"{repository.Url.AbsoluteUri.TrimEnd('/')}/settings/actions/runners")));
        }

        return result;
    }

    /// <summary>Reads issues or pull requests.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="section">The selected issue kind.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The issue snapshot.</returns>
    private static async Task<IReadOnlyList<HubItem>> IssuesAsync(HostedRepository repository, string section, CancellationToken token)
    {
        if (section == IssuesSection)
        {
            var data = await GraphAsync(IssueQuery, new() { ["owner"] = repository.Organization, ["name"] = repository.Name }, token);
            return IssueItems(repository, data);
        }

        var response = await ApiAsync($"{RepositoryPath(repository)}/pulls?state=all&per_page=100", GetMethod, null, token);
        var result = new List<HubItem>();
        foreach (var row in Rows(response))
        {
            var revision = Text(row?["head"], "sha");
            result.Add(new(Text(row, "number"), Text(row, TitleField), $"{Text(row, StateField)}\n{Text(row, BodyField)}", Link(row, repository), revision));
        }

        return result;
    }
}
