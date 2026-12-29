// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Manages hosted GitHub resources using the locally signed-in GitHub CLI.</summary>
internal static partial class GitHubHub
{
    /// <summary>The TitleLabel value.</summary>
    private const string TitleLabel = "Title";

    /// <summary>The CommentAction value.</summary>
    private const string CommentAction = "Comment";

    /// <summary>The CloseAction value.</summary>
    private const string CloseAction = "Close";

    /// <summary>The ReopenAction value.</summary>
    private const string ReopenAction = "Reopen";

    /// <summary>The BaseBranchLabel value.</summary>
    private const string BaseBranchLabel = "Base branch";

    /// <summary>The DispatchAction value.</summary>
    private const string DispatchAction = "Dispatch workflow";

    /// <summary>The EnableWorkflowAction value.</summary>
    private const string EnableWorkflowAction = "Enable workflow";

    /// <summary>The DisableWorkflowAction value.</summary>
    private const string DisableWorkflowAction = "Disable workflow";

    /// <summary>The TitleField value.</summary>
    private const string TitleField = "title";

    /// <summary>The StateField value.</summary>
    private const string StateField = "state";

    /// <summary>The AgentsSection value.</summary>
    private const string AgentsSection = "Agents";

    /// <summary>The IssuesSection value.</summary>
    private const string IssuesSection = "Issues";

    /// <summary>The PatchMethod value.</summary>
    private const string PatchMethod = "PATCH";

    /// <summary>The IssuePath value.</summary>
    private const string IssuePath = "/issues/";

    /// <summary>The PullPath value.</summary>
    private const string PullPath = "/pulls/";

    /// <summary>The GitHubHost value.</summary>
    private const string GitHubHost = "github.com";

    /// <summary>The BodyField value.</summary>
    private const string BodyField = "body";

    /// <summary>The PullRequestsSection value.</summary>
    private const string PullRequestsSection = "Pull requests";

    /// <summary>The ActionsSection value.</summary>
    private const string ActionsSection = "Actions";

    /// <summary>The DiscussionsSection value.</summary>
    private const string DiscussionsSection = "Discussions";

    /// <summary>The RunnersSection value.</summary>
    private const string RunnersSection = "Runners";

    /// <summary>The WikiSection value.</summary>
    private const string WikiSection = "Wiki";

    /// <summary>The PostMethod value.</summary>
    private const string PostMethod = "POST";

    /// <summary>The GetMethod value.</summary>
    private const string GetMethod = "GET";

    /// <summary>The PutMethod value.</summary>
    private const string PutMethod = "PUT";

    /// <summary>Gets the supported commands and their input labels.</summary>
    /// <param name="section">The selected resource section.</param>
    /// <returns>The available commands.</returns>
    internal static IReadOnlyList<HubAction> Actions(string section) => section switch
    {
        IssuesSection => [new("Create issue", TitleLabel, "Body", NeedsItem: false),
            new("Edit issue", TitleLabel, "Body"),
            new(CommentAction, CommentAction),
            new(CloseAction),
            new(ReopenAction),
            new("Assign Copilot", BaseBranchLabel, "Instructions")],
        PullRequestsSection => [new("Create pull request", TitleLabel, "Head branch", BaseBranchLabel, false),
            new(CommentAction, CommentAction),
            new("Approve", "Review comment"),
            new("Request changes", "Review comment"),
            new("Merge"),
            new("Squash merge"),
            new(CloseAction),
            new(ReopenAction)],
        ActionsSection => [new(DispatchAction, "Branch", "Inputs (JSON object)"),
            new(EnableWorkflowAction),
            new(DisableWorkflowAction),
            new("Rerun"),
            new("Cancel run")],
        DiscussionsSection => [new("Create discussion", TitleLabel, "Body", "Category ID", false),
            new("Edit discussion", TitleLabel, "Body"),
            new(CommentAction, CommentAction),
            new(CloseAction),
            new(ReopenAction)],
        AgentsSection => [new("Start Copilot task", "Prompt", BaseBranchLabel, NeedsItem: false)],
        RunnersSection => [new("Remove runner")],
        WikiSection => [new("Enable wiki", NeedsItem: false)],
        _ => [],
    };

    /// <summary>Reads the first hundred resources of each displayed kind.</summary>
    /// <param name="repository">The account-bound repository.</param>
    /// <param name="section">The resource section.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The current resource snapshot.</returns>
    /// <exception cref="ArgumentException">The section is unknown.</exception>
    internal static async Task<IReadOnlyList<HubItem>> ListAsync(HostedRepository repository, string section, CancellationToken token)
    {
        await CheckAccountAsync(repository, token);
        return section switch
        {
            WikiSection => await WikiAsync(repository, token),
            DiscussionsSection => await DiscussionsAsync(repository, token),
            ActionsSection => await WorkflowsAsync(repository, token),
            AgentsSection => await AgentsAsync(repository, token),
            RunnersSection => await RunnersAsync(repository, token),
            IssuesSection or PullRequestsSection => await IssuesAsync(repository, section, token),
            _ => throw new ArgumentException("Unknown GitHub section.", nameof(section)),
        };
    }

    /// <summary>Executes a selected command after checking the active account again.</summary>
    /// <param name="repository">The account-bound repository.</param>
    /// <param name="section">The selected section.</param>
    /// <param name="action">The advertised command.</param>
    /// <param name="item">The selected resource, if needed.</param>
    /// <param name="values">The entered values.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>A short operation result.</returns>
    /// <exception cref="InvalidOperationException">GitHub rejected the merge.</exception>
    internal static async Task<string> ExecuteAsync(
        HostedRepository repository,
        string section,
        HubAction action,
        HubItem? item,
        HubInputs values,
        CancellationToken token)
    {
        ValidateAction(section, action, item);
        await CheckAccountAsync(repository, token);
        var result = section == DiscussionsSection
            ? await DiscussionAsync(repository, action.Name, item, values, token)
            : await SendActionAsync(repository, section, action, item, values, token);
        if (result?["merged"] is JsonValue merged && !merged.GetValue<bool>())
        {
            throw new InvalidOperationException("GitHub did not merge the pull request. Refresh and check required reviews and checks.");
        }

        return $"{action.Name} completed.";
    }

    /// <summary>Builds a REST command independently of authentication and transport.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="section">The section.</param>
    /// <param name="action">The advertised command.</param>
    /// <param name="item">The selected resource.</param>
    /// <param name="values">The entered values.</param>
    /// <returns>The endpoint, method and JSON body.</returns>
    internal static (string Endpoint, string Method, JsonObject? Body) Request(
        HostedRepository repository,
        string section,
        HubAction action,
        HubItem? item,
        HubInputs values)
    {
        ValidateAction(section, action, item);
        RepositoryAttribution.Check(action, item, values);
        var path = RepositoryPath(repository);
        return section switch
        {
            ActionsSection => WorkflowRequest(path, action.Name, item, values),
            AgentsSection => ($"agents/{path}/tasks", PostMethod,
                new() { ["prompt"] = Required(values.First, "Prompt"), ["base_ref"] = Required(values.Second, BaseBranchLabel) }),
            RunnersSection => ($"{path}/actions/runners/{TypedId(item, "runner:")}", "DELETE", null),
            WikiSection => (path, PatchMethod, new() { ["has_wiki"] = true }),
            _ => IssueRequest(repository, section, action.Name, item, values),
        };
    }

    /// <summary>Rejects commands not advertised for the section.</summary>
    /// <param name="section">The selected section.</param>
    /// <param name="action">The command.</param>
    /// <param name="item">The selected resource.</param>
    /// <exception cref="ArgumentException">The command is unknown.</exception>
    /// <exception cref="InvalidOperationException">A resource is missing.</exception>
    private static void ValidateAction(string section, HubAction action, HubItem? item)
    {
        var supported = false;
        foreach (var candidate in Actions(section))
        {
            if (candidate != action)
            {
                continue;
            }

            supported = true;
            break;
        }

        if (!supported)
        {
            throw new ArgumentException("Unsupported GitHub action.", nameof(action));
        }

        if (action.NeedsItem && item is null)
        {
            throw new InvalidOperationException("Select a resource first.");
        }
    }

    /// <summary>Sends a prepared REST command.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="section">The section.</param>
    /// <param name="action">The command.</param>
    /// <param name="item">The resource.</param>
    /// <param name="values">The input.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The API result.</returns>
    private static Task<JsonNode?> SendActionAsync(
        HostedRepository repository,
        string section,
        HubAction action,
        HubItem? item,
        HubInputs values,
        CancellationToken token)
    {
        var request = Request(repository, section, action, item, values);
        return ApiAsync(request.Endpoint, request.Method, request.Body, token);
    }

    /// <summary>Checks that the current stored CLI account matches the repository account.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="token">The token.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="InvalidOperationException">The operation cannot be completed for this resource.</exception>
    private static async Task CheckAccountAsync(HostedRepository repository, CancellationToken token)
    {
        if (repository.Provider != "GitHub" || repository.Url.Scheme != Uri.UriSchemeHttps || repository.Url.Host != GitHubHost)
        {
            throw new InvalidOperationException("Select a GitHub.com repository.");
        }

        var account = await ApiAsync("user", GetMethod, null, token);
        if (string.IsNullOrWhiteSpace(repository.Account) || !string.Equals(Text(account, "login"), repository.Account, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The signed-in GitHub account changed. Refresh repositories before continuing.");
        }
    }

    /// <summary>Builds the escaped repository API path.</summary>
    /// <param name="repository">The repository.</param>
    /// <returns>The operation result.</returns>
    private static string RepositoryPath(HostedRepository repository)
    {
        var owner = Uri.EscapeDataString(Required(repository.Organization, "Owner"));
        var name = Uri.EscapeDataString(Required(repository.Name, "Repository"));
        return $"repos/{owner}/{name}";
    }

    /// <summary>Reads a required input.</summary>
    /// <param name="value">The value.</param>
    /// <param name="label">The label.</param>
    /// <returns>The operation result.</returns>
    private static string Required(string value, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, label);
        return value.Trim();
    }

    /// <summary>Reads an identifier for the expected resource kind.</summary>
    /// <param name="item">The item.</param>
    /// <param name="prefix">The prefix.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="InvalidOperationException">The operation cannot be completed for this resource.</exception>
    private static string TypedId(HubItem? item, string prefix)
    {
        if (item is not null && item.Id.StartsWith(prefix, StringComparison.Ordinal)
            && long.TryParse(item.Id.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return item.Id[prefix.Length..];
        }

        throw new InvalidOperationException($"Select a {prefix.TrimEnd(':')} resource.");
    }

    /// <summary>Reads a JSON scalar as display text.</summary>
    /// <param name="value">The value.</param>
    /// <param name="name">The name.</param>
    /// <returns>The operation result.</returns>
    private static string Text(JsonNode? value, string name) => value?[name]?.ToString() ?? string.Empty;

    /// <summary>Enumerates a JSON collection.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The operation result.</returns>
    private static JsonArray Rows(JsonNode? value) => value as JsonArray ?? [];

    /// <summary>Gets a safe hosted link.</summary>
    /// <param name="value">The value.</param>
    /// <param name="repository">The repository.</param>
    /// <returns>The operation result.</returns>
    private static Uri Link(JsonNode? value, HostedRepository repository)
    {
        var address = Text(value, "html_url") is { Length: > 0 } html ? html : Text(value, "url");
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == GitHubHost
            ? uri
            : repository.Url;
    }

    /// <summary>Runs an API operation without a shell or exposing CLI credentials.</summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="method">The method.</param>
    /// <param name="body">The body.</param>
    /// <param name="token">The token.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="InvalidOperationException">The operation cannot be completed for this resource.</exception>
    private static async Task<JsonNode?> ApiAsync(string endpoint, string method, JsonObject? body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<string> arguments =
        [
            "api", "--hostname", GitHubHost, "--method", method, "-H", "Accept: application/vnd.github+json",
            "-H", "X-GitHub-Api-Version: 2022-11-28", endpoint,
        ];
        if (body is not null)
        {
            arguments.Add("--input");
            arguments.Add("-");
        }

        var response = await RepositoryCatalog.GitHubApiAsync([.. arguments], body?.ToJsonString(), token).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(response) ? null : JsonNode.Parse(response);
    }

    /// <summary>Sends a GraphQL operation and rejects partial error responses.</summary>
    /// <param name="query">The query.</param>
    /// <param name="variables">The variables.</param>
    /// <param name="token">The token.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="InvalidOperationException">The operation cannot be completed for this resource.</exception>
    private static async Task<JsonNode?> GraphAsync(string query, JsonObject variables, CancellationToken token)
    {
        var response = await ApiAsync("graphql", PostMethod, new() { [nameof(query)] = query, [nameof(variables)] = variables }, token);
        return response?["errors"] is JsonArray { Count: > 0 } ? throw new InvalidOperationException("GitHub could not complete the discussion operation. Check permissions and refresh.") : response;
    }

    /// <summary>Creates or updates a discussion with GraphQL variables.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="action">The action.</param>
    /// <param name="item">The item.</param>
    /// <param name="values">The values.</param>
    /// <param name="token">The token.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="InvalidOperationException">The operation cannot be completed for this resource.</exception>
    private static async Task<JsonNode?> DiscussionAsync(HostedRepository repository, string action, HubItem? item, HubInputs values, CancellationToken token)
    {
        if (item?.Id.StartsWith("category:", StringComparison.Ordinal) == true)
        {
            throw new InvalidOperationException("Select a discussion rather than a category.");
        }

        var input = new JsonObject { ["discussionId"] = item?.Id };
        var mutation = action switch
        {
            "Create discussion" => "createDiscussion",
            "Edit discussion" => "updateDiscussion",
            CommentAction => "addDiscussionComment",
            CloseAction => "closeDiscussion",
            _ => "reopenDiscussion",
        };
        if (action == "Create discussion")
        {
            var metadata = await ApiAsync(RepositoryPath(repository), GetMethod, null, token);
            input = new()
            {
                ["repositoryId"] = Text(metadata, "node_id"),
                ["categoryId"] = Required(values.Third, "Category ID"),
                [TitleField] = Required(values.First, TitleLabel),
                [BodyField] = Required(values.Second, "Body"),
            };
        }
        else if (action == "Edit discussion")
        {
            input[TitleField] = Required(values.First, TitleLabel);
            input[BodyField] = values.Second;
        }
        else if (action == CommentAction)
        {
            input[BodyField] = Required(values.First, CommentAction);
        }

        var type = $"{char.ToUpperInvariant(mutation[0])}{mutation[1..]}Input";
        var query = $$$"""mutation($input:{{{type}}}!){ {{{mutation}}}(input:$input){clientMutationId}}""";
        return await GraphAsync(query, new() { [nameof(input)] = input }, token);
    }
}
