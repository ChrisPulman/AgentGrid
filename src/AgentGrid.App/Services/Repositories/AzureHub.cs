// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Native Azure DevOps repository operations using the existing Azure CLI identity.</summary>
internal static partial class AzureHub
{
    /// <summary>The native API value id.</summary>
    private const string IdKey = "id";

    /// <summary>The native API value Name.</summary>
    private const string NameLabel = "Name";

    /// <summary>The title input label.</summary>
    private const string TitleLabel = "Title";

    /// <summary>The description input label.</summary>
    private const string DescriptionLabel = "Description";

    /// <summary>The comment operation and label.</summary>
    private const string CommentLabel = "Comment";

    /// <summary>The native request timeout.</summary>
    private const int RequestTimeoutSeconds = 60;

    /// <summary>Lists the supported explicit mutations.</summary>
    /// <param name="section">The hub section.</param>
    /// <returns>Available actions and their input labels.</returns>
    internal static IReadOnlyList<HubAction> Actions(string section) => section switch
    {
        "Issues" => [new("Create work item", TitleLabel, DescriptionLabel, "Work item type", false), new("Update work item", TitleLabel, DescriptionLabel, "State"), new(CommentLabel, CommentLabel)],
        "Pull requests" => [new("Create pull request", TitleLabel, "Source branch", "Target branch", false), new("Approve"), new("Request changes"), new(CommentLabel, CommentLabel), new("Merge")],
        "Actions" => [new("Run pipeline", "Branch"), new("Cancel run")],
        "Discussions" => [new("Create discussion", TitleLabel, DescriptionLabel, "Work item type", false), new(CommentLabel, CommentLabel)],
        "Agents" => [new("Enable agent"), new("Disable agent")],
        "Wiki" => [new("Create wiki", NameLabel, NeedsItem: false), new("Create page", "Page path", "Markdown content")],
        _ => [],
    };

    /// <summary>Loads server records using the selected signed-in account.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="section">The hub section.</param>
    /// <param name="token">Cancels the request.</param>
    /// <returns>Native records with navigation URLs.</returns>
    internal static async Task<IReadOnlyList<HubItem>> ListAsync(HostedRepository repository, string section, CancellationToken token)
    {
        using var client = await ClientAsync(repository, token).ConfigureAwait(false);
        return section switch
        {
            "Issues" or "Discussions" => await ListWorkItemsAsync(repository, client, token).ConfigureAwait(false),
            "Pull requests" => await ListPullRequestsAsync(repository, client, token).ConfigureAwait(false),
            "Actions" => await ListPipelinesAsync(repository, client, token).ConfigureAwait(false),
            "Agents" => await ListAgentsAsync(repository, client, token).ConfigureAwait(false),
            "Wiki" => await ListWikisAsync(repository, client, token).ConfigureAwait(false),
            _ => [],
        };
    }

    /// <summary>Reads native section records.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="client">The authenticated client.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The section records.</returns>
    private static async Task<List<HubItem>> ListWorkItemsAsync(HostedRepository repository, HttpClient client, CancellationToken token)
    {
        var root = Root(repository);
        var result = new List<HubItem>();
        var project = repository.Project.Replace("'", "''", StringComparison.Ordinal);
        var queryBody = new JsonObject { ["query"] = $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '{project}' ORDER BY [System.ChangedDate] DESC" };
        var query = await SendAsync(client, HttpMethod.Post, $"{root}/_apis/wit/wiql?$top=100&api-version=7.1", queryBody, token).ConfigureAwait(false);
        var ids = new List<string>();
        foreach (var workItem in Values(query, "workItems"))
        {
            ids.Add(Text(workItem, IdKey));
        }

        if (ids.Count == 0)
        {
            return result;
        }

        var items = await SendAsync(client, HttpMethod.Get, $"{root}/_apis/wit/workitems?ids={string.Join(',', ids)}&api-version=7.1", null, token).ConfigureAwait(false);
        foreach (var entry in Values(items))
        {
            var id = Text(entry, IdKey);
            var fields = entry?["fields"];
            var detail = $"{Text(fields, "System.WorkItemType")} · {Text(fields, "System.State")}\n{Text(fields, "System.Description")}";
            result.Add(new(id, Text(fields, "System.Title"), detail, new Uri($"{root}/_workitems/edit/{Escape(id)}"), Text(entry, "rev")));
        }

        return result;
    }

    /// <summary>Reads native section records.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="client">The authenticated client.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The section records.</returns>
    private static async Task<List<HubItem>> ListPullRequestsAsync(HostedRepository repository, HttpClient client, CancellationToken token)
    {
        var root = Root(repository);
        var git = $"{root}/_apis/git/repositories/{Escape(repository.Name)}";
        var result = new List<HubItem>();
        var items = await SendAsync(client, HttpMethod.Get, $"{git}/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1", null, token).ConfigureAwait(false);
        foreach (var entry in Values(items))
        {
            var id = Text(entry, "pullRequestId");
            var detail = $"{Text(entry, "sourceRefName")} → {Text(entry, "targetRefName")}\n{Text(entry, "description")}";
            var url = new Uri($"{root}/_git/{Escape(repository.Name)}/pullrequest/{Escape(id)}");
            result.Add(new(id, Text(entry, "title"), detail, url, Text(entry?["lastMergeSourceCommit"], "commitId")));
        }

        return result;
    }

    /// <summary>Reads native section records.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="client">The authenticated client.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The section records.</returns>
    private static async Task<List<HubItem>> ListPipelinesAsync(HostedRepository repository, HttpClient client, CancellationToken token)
    {
        var root = Root(repository);
        var git = $"{root}/_apis/git/repositories/{Escape(repository.Name)}";
        var result = new List<HubItem>();
        var details = await SendAsync(client, HttpMethod.Get, $"{git}?api-version=7.1", null, token).ConfigureAwait(false);
        var repositoryId = Escape(Text(details, IdKey));
        var definitions = await SendAsync(
            client,
            HttpMethod.Get,
            $"{root}/_apis/build/definitions?repositoryId={repositoryId}&repositoryType=TfsGit&api-version=7.1",
            null,
            token).ConfigureAwait(false);
        foreach (var entry in Values(definitions))
        {
            var id = Text(entry, IdKey);
            result.Add(new($"pipeline:{id}", Text(entry, "name"), "Pipeline", new Uri($"{root}/_build?definitionId={Escape(id)}")));
        }

        var runs = await SendAsync(client, HttpMethod.Get, $"{root}/_apis/build/builds?repositoryId={repositoryId}&repositoryType=TfsGit&$top=50&api-version=7.1", null, token).ConfigureAwait(false);
        foreach (var entry in Values(runs))
        {
            var id = Text(entry, IdKey);
            result.Add(new($"run:{id}", Text(entry, "buildNumber"), $"{Text(entry, "status")} · {Text(entry, "result")}", new Uri($"{root}/_build/results?buildId={Escape(id)}")));
        }

        return result;
    }

    /// <summary>Reads native section records.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="client">The authenticated client.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The section records.</returns>
    private static async Task<List<HubItem>> ListAgentsAsync(HostedRepository repository, HttpClient client, CancellationToken token)
    {
        var result = new List<HubItem>();
        var pools = await SendAsync(client, HttpMethod.Get, $"https://dev.azure.com/{Escape(repository.Organization)}/_apis/distributedtask/pools?api-version=7.1", null, token).ConfigureAwait(false);
        foreach (var pool in Values(pools))
        {
            var poolId = Text(pool, IdKey);
            var agentsUrl = $"https://dev.azure.com/{Escape(repository.Organization)}/_apis/distributedtask/pools/{Escape(poolId)}/agents?api-version=7.1";
            var agents = await SendAsync(client, HttpMethod.Get, agentsUrl, null, token).ConfigureAwait(false);
            foreach (var agent in Values(agents))
            {
                var detail = $"{Text(pool, "name")} · {Text(agent, "status")} · enabled: {Text(agent, "enabled")}";
                var url = new Uri($"https://dev.azure.com/{Escape(repository.Organization)}/_settings/agentpools?poolId={Escape(poolId)}");
                result.Add(new($"{poolId}:{Text(agent, IdKey)}", Text(agent, "name"), detail, url));
            }
        }

        return result;
    }

    /// <summary>Reads native section records.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="client">The authenticated client.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The section records.</returns>
    private static async Task<List<HubItem>> ListWikisAsync(HostedRepository repository, HttpClient client, CancellationToken token)
    {
        var root = Root(repository);
        var result = new List<HubItem>();
        var wikis = await SendAsync(client, HttpMethod.Get, $"{root}/_apis/wiki/wikis?api-version=7.1", null, token).ConfigureAwait(false);
        foreach (var wiki in Values(wikis))
        {
            result.Add(new(Text(wiki, IdKey), Text(wiki, "name"), Text(wiki, "type"), new Uri($"{root}/_wiki/wikis/{Escape(Text(wiki, IdKey))}")));
        }

        return result;
    }

    /// <summary>Builds a fixed Azure DevOps project URL.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <returns>The project URL.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Root(HostedRepository repository) => $"https://dev.azure.com/{Escape(repository.Organization)}/{Escape(repository.Project)}";

    /// <summary>Escapes one path or query component.</summary>
    /// <param name="value">The component.</param>
    /// <returns>The escaped component.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Escape(string value) => Uri.EscapeDataString(value);

    /// <summary>Reads a scalar without reflection serialization.</summary>
    /// <param name="node">The JSON object.</param>
    /// <param name="key">The property name.</param>
    /// <returns>The scalar text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Text(JsonNode? node, string key) => node?[key]?.ToString() ?? string.Empty;

    /// <summary>Enumerates a response array.</summary>
    /// <param name="node">The JSON object.</param>
    /// <param name="key">The array property.</param>
    /// <returns>The response array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonArray Values(JsonNode? node, string key = "value") => node?[key] is JsonArray array ? array : [];

    /// <summary>Obtains a fresh bearer token after checking the selected account.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The authenticated client.</returns>
    /// <exception cref="InvalidOperationException">Authentication changed or is unavailable.</exception>
    private static async Task<HttpClient> ClientAsync(HostedRepository repository, CancellationToken token)
    {
        var account = await AccountAsync(token).ConfigureAwait(false);
        if (!string.Equals(account.Trim(), repository.Account, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The Azure CLI account changed. Refresh repositories and select the signed-in account.");
        }

        var bearer = await RepositoryCatalog.RunAzAsync(
            ["account", "get-access-token", "--resource", "499b84ac-1321-427f-aa17-267ca6975798", "--query", "accessToken", "--output", "tsv", "--only-show-errors"],
            token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(bearer))
        {
            throw new InvalidOperationException("Azure DevOps authentication is unavailable. Sign in using Azure CLI.");
        }

        var current = await AccountAsync(token).ConfigureAwait(false);
        if (!string.Equals(current.Trim(), repository.Account, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The Azure CLI account changed. Refresh repositories before continuing.");
        }

        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds) };
        client.DefaultRequestHeaders.Authorization = new("Bearer", bearer.Trim());
        client.DefaultRequestHeaders.Add("X-TFS-FedAuthRedirect", "Suppress");
        return client;
    }

    /// <summary>Sends bounded native API requests without exposing service diagnostics or credentials.</summary>
    /// <param name="client">The authenticated client.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="url">The API URL.</param>
    /// <param name="body">The request body.</param>
    /// <param name="token">Cancellation.</param>
    /// <param name="contentType">The body media type.</param>
    /// <returns>The response document.</returns>
    /// <exception cref="InvalidOperationException">The service rejected the operation.</exception>
    private static async Task<JsonNode?> SendAsync(HttpClient client, HttpMethod method, string url, JsonNode? body, CancellationToken token, string contentType = "application/json")
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, contentType);
        }

        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Azure DevOps request failed (HTTP {(int)response.StatusCode}). Check permissions and refresh the selected item.");
        }

        var content = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return content.Length == 0 ? null : JsonNode.Parse(content);
    }

    /// <summary>Reads the current account with fixed CLI arguments.</summary>
    /// <param name="token">Cancellation.</param>
    /// <returns>The account name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<string> AccountAsync(CancellationToken token) => RepositoryCatalog.RunAzAsync(
        ["account", "show", "--query", "user.name", "--output", "tsv", "--only-show-errors"],
        token);
}
