// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Explicit Azure DevOps mutations.</summary>
internal static partial class AzureHub
{
    /// <summary>The Azure DevOps approval vote.</summary>
    private const int ApprovalVote = 10;

    /// <summary>The Azure DevOps rejection vote.</summary>
    private const int RejectionVote = -10;

    /// <summary>The native API value application/json.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>The native API value Issues.</summary>
    private const string IssuesSection = "Issues";

    /// <summary>The native API value Pull requests.</summary>
    private const string PullRequestsSection = "Pull requests";

    /// <summary>The native API value status.</summary>
    private const string StatusKey = "status";

    /// <summary>Executes one explicitly selected action after rechecking the Azure CLI account.</summary>
    /// <param name="repository">The selected repository.</param>
    /// <param name="section">The selected section.</param>
    /// <param name="action">The selected action.</param>
    /// <param name="item">The selected server record.</param>
    /// <param name="values">The labeled input values.</param>
    /// <param name="token">Cancels execution.</param>
    /// <returns>A confirmation for the UI.</returns>
    /// <exception cref="ArgumentException">The operation or required input is invalid.</exception>
    /// <exception cref="InvalidOperationException">An item is required.</exception>
    internal static async Task<string> ExecuteAsync(HostedRepository repository, string section, HubAction action, HubItem? item, HubInputs values, CancellationToken token)
    {
        if (!Supports(section, action))
        {
            throw new ArgumentException("Choose a supported Azure DevOps action.", nameof(action));
        }

        if (action.NeedsItem && item is null)
        {
            throw new InvalidOperationException("Select an item first.");
        }

        if (action.First.Length > 0 && action.Name is not "Update work item" && string.IsNullOrWhiteSpace(values.First))
        {
            throw new ArgumentException($"Enter {action.First.ToLowerInvariant()}.", nameof(values.First));
        }

        RepositoryAttribution.Check(action, item, values);
        using var client = await ClientAsync(repository, token).ConfigureAwait(false);
        var context = new Mutation(repository, action, item, values, client, token);
        var request = await BuildAsync(context, section).ConfigureAwait(false);
        _ = await SendAsync(client, request.Method, request.Url, request.Body, token, request.ContentType).ConfigureAwait(false);
        return $"{action.Name} completed.";
    }

    /// <summary>Routes a validated operation to its request builder.</summary>
    /// <param name="context">The operation context.</param>
    /// <param name="section">The section.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The operation is unsupported.</exception>
    internal static Task<Request> BuildAsync(Mutation context, string section) => section switch
    {
        IssuesSection or "Discussions" => Task.FromResult(BuildWorkItem(context)),
        PullRequestsSection => BuildPullRequest(context),
        "Actions" => Task.FromResult(context.Action.Name == "Run pipeline" ? RunPipeline(context) : CancelRun(context)),
        "Agents" => Task.FromResult(SetAgentEnabled(context)),
        "Wiki" => context.Action.Name == "Create wiki" ? CreateWikiAsync(context) : Task.FromResult(CreateWikiPage(context)),
        _ => throw new InvalidOperationException("Unsupported Azure DevOps action."),
    };

    /// <summary>Routes work item operations.</summary>
    /// <param name="context">The operation context.</param>
    /// <returns>The native request.</returns>
    private static Request BuildWorkItem(Mutation context) => context.Action.Name switch
    {
        "Create work item" or "Create discussion" => CreateWorkItem(context),
        "Update work item" => UpdateWorkItem(context),
        _ => AddWorkItemComment(context),
    };

    /// <summary>Routes pull request operations.</summary>
    /// <param name="context">The operation context.</param>
    /// <returns>The native request.</returns>
    private static Task<Request> BuildPullRequest(Mutation context) => context.Action.Name switch
    {
        "Create pull request" => Task.FromResult(CreatePullRequest(context)),
        "Comment" => Task.FromResult(AddPullRequestComment(context)),
        "Merge" => MergePullRequestAsync(context),
        _ => ReviewPullRequestAsync(context),
    };

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request CreateWorkItem(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var root = Root(repository);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        url = $"{root}/_apis/wit/workitems/${Escape(string.IsNullOrWhiteSpace(values.Third) ? "Issue" : values.Third.Trim())}?api-version=7.1";
        body = new JsonArray(Patch("/fields/System.Title", values.First), Patch("/fields/System.Description", values.Second));
        return new(method, url, body, "application/json-patch+json");
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request UpdateWorkItem(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var item = context.Item;
        var root = Root(repository);
        var id = Escape(item?.Id ?? string.Empty);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var changes = new JsonArray();
        if (!string.IsNullOrWhiteSpace(item!.Revision))
        {
            changes.Add((JsonNode)new JsonObject { ["op"] = "test", ["path"] = "/rev", ["value"] = int.Parse(item.Revision, CultureInfo.InvariantCulture) });
        }

        if (!string.IsNullOrWhiteSpace(values.First))
        {
            changes.Add((JsonNode)Patch("/fields/System.Title", values.First));
        }

        if (!string.IsNullOrWhiteSpace(values.Second))
        {
            changes.Add((JsonNode)Patch("/fields/System.Description", values.Second));
        }

        if (!string.IsNullOrWhiteSpace(values.Third))
        {
            changes.Add((JsonNode)Patch("/fields/System.State", values.Third));
        }

        url = $"{root}/_apis/wit/workitems/{id}?api-version=7.1";
        body = changes;
        method = HttpMethod.Patch;
        return new(method, url, body, "application/json-patch+json");
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request AddWorkItemComment(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var item = context.Item;
        var root = Root(repository);
        var id = Escape(item?.Id ?? string.Empty);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        url = $"{root}/_apis/wit/workItems/{id}/comments?api-version=7.1-preview.4";
        body = new JsonObject { ["text"] = values.First };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request CreatePullRequest(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var root = Root(repository);
        var git = $"{root}/_apis/git/repositories/{Escape(repository.Name)}/pullrequests";
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        url = $"{git}?api-version=7.1";
        body = new JsonObject { ["title"] = values.First, ["sourceRefName"] = Branch(values.Second), ["targetRefName"] = Branch(values.Third) };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request AddPullRequestComment(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var item = context.Item;
        var root = Root(repository);
        var git = $"{root}/_apis/git/repositories/{Escape(repository.Name)}/pullrequests";
        var id = Escape(item?.Id ?? string.Empty);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        url = $"{git}/{id}/threads?api-version=7.1";
        body = new JsonObject { ["comments"] = new JsonArray(new JsonObject { ["parentCommentId"] = 0, ["content"] = values.First, ["commentType"] = 1 }), [StatusKey] = 1 };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static async Task<Request> ReviewPullRequestAsync(Mutation context)
    {
        var repository = context.Repository;
        var item = context.Item;
        var action = context.Action;
        var client = context.Client;
        var token = context.Token;
        var root = Root(repository);
        var git = $"{root}/_apis/git/repositories/{Escape(repository.Name)}/pullrequests";
        var id = Escape(item?.Id ?? string.Empty);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var identityUrl = $"https://dev.azure.com/{Escape(repository.Organization)}/_apis/connectionData?connectOptions=1&api-version=7.1-preview.1";
        var identity = await SendAsync(client, HttpMethod.Get, identityUrl, null, token).ConfigureAwait(false);
        var reviewer = Text(identity?["authenticatedUser"], IdKey);
        if (!Guid.TryParse(reviewer, out _))
        {
            throw new InvalidOperationException("The current Azure DevOps reviewer identity is unavailable.");
        }

        _ = await VerifyHeadAsync(context).ConfigureAwait(false);
        url = $"{git}/{id}/reviewers/{Escape(reviewer)}?api-version=7.1";
        method = HttpMethod.Put;
        body = new JsonObject { ["vote"] = action.Name == "Approve" ? ApprovalVote : RejectionVote };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static async Task<string> VerifyHeadAsync(Mutation context)
    {
        var item = context.Item!;
        var repository = context.Repository;
        var url = $"{Root(repository)}/_apis/git/repositories/{Escape(repository.Name)}/pullrequests/{Escape(item.Id)}?api-version=7.1";
        var pull = await SendAsync(context.Client, HttpMethod.Get, url, null, context.Token).ConfigureAwait(false);
        var commit = Text(pull?["lastMergeSourceCommit"], "commitId");
        if (item!.Revision.Length == 0 || !string.Equals(commit, item.Revision, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The pull request changed. Refresh and review its latest source commit before reviewing or merging.");
        }

        return commit;
    }

    /// <summary>Completes the reviewed head while preserving branch policies.</summary>
    /// <param name="context">The selected pull request.</param>
    /// <returns>The completion request.</returns>
    private static async Task<Request> MergePullRequestAsync(Mutation context)
    {
        var repository = context.Repository;
        var commit = await VerifyHeadAsync(context).ConfigureAwait(false);
        var url = $"{Root(repository)}/_apis/git/repositories/{Escape(repository.Name)}/pullrequests/{Escape(context.Item!.Id)}?api-version=7.1";
        var method = HttpMethod.Patch;
        var body = new JsonObject
        {
            [StatusKey] = "completed",
            ["lastMergeSourceCommit"] = new JsonObject { ["commitId"] = commit },
            ["completionOptions"] = new JsonObject { ["bypassPolicy"] = false, ["deleteSourceBranch"] = false },
        };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request RunPipeline(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var item = context.Item;
        var root = Root(repository);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var pipeline = ItemNumber(item!, "pipeline:");
        url = $"{root}/_apis/pipelines/{pipeline}/runs?api-version=7.1";
        body = new JsonObject { ["resources"] = new JsonObject { ["repositories"] = new JsonObject { ["self"] = new JsonObject { ["refName"] = Branch(values.First) } } } };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request CancelRun(Mutation context)
    {
        var repository = context.Repository;
        var item = context.Item;
        var root = Root(repository);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var run = ItemNumber(item!, "run:");
        url = $"{root}/_apis/build/builds/{run}?api-version=7.1";
        method = HttpMethod.Patch;
        body = new JsonObject { [StatusKey] = "cancelling" };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request SetAgentEnabled(Mutation context)
    {
        var repository = context.Repository;
        var item = context.Item;
        var action = context.Action;
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var parts = item!.Id.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var pool) || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out var agent))
        {
            throw new InvalidOperationException("Select an Azure DevOps pool agent.");
        }

        url = $"https://dev.azure.com/{Escape(repository.Organization)}/_apis/distributedtask/pools/{pool}/agents/{agent}?api-version=7.1";
        method = HttpMethod.Patch;
        body = new JsonObject { [IdKey] = agent, ["enabled"] = action.Name == "Enable agent" };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static async Task<Request> CreateWikiAsync(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var client = context.Client;
        var token = context.Token;
        var root = Root(repository);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        var projectUrl = $"https://dev.azure.com/{Escape(repository.Organization)}/_apis/projects/{Escape(repository.Project)}?api-version=7.1";
        var project = await SendAsync(client, HttpMethod.Get, projectUrl, null, token).ConfigureAwait(false);
        url = $"{root}/_apis/wiki/wikis?api-version=7.1";
        body = new JsonObject { ["name"] = values.First, ["type"] = "projectWiki", ["projectId"] = Text(project, IdKey) };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds the selected native operation.</summary>
    /// <param name="context">The validated operation context.</param>
    /// <returns>The native request.</returns>
    /// <exception cref="InvalidOperationException">The server record changed or does not match the operation.</exception>
    private static Request CreateWikiPage(Mutation context)
    {
        var repository = context.Repository;
        var values = context.Inputs;
        var item = context.Item;
        var root = Root(repository);
        var id = Escape(item?.Id ?? string.Empty);
        var method = HttpMethod.Post;
        string url;
        JsonNode? body;
        url = $"{root}/_apis/wiki/wikis/{id}/pages?path={Escape(values.First)}&api-version=7.1";
        method = HttpMethod.Put;
        body = new JsonObject { ["content"] = values.Second };
        return new(method, url, body, JsonMediaType);
    }

    /// <summary>Builds one JSON patch operation.</summary>
    /// <param name="path">The field path.</param>
    /// <param name="value">The field value.</param>
    /// <returns>The patch operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonObject Patch(string path, string value) => new() { ["op"] = "add", [nameof(path)] = path, [nameof(value)] = value };

    /// <summary>Normalizes a branch name while rejecting missing refs.</summary>
    /// <param name="value">The branch.</param>
    /// <returns>The qualified ref.</returns>
    /// <exception cref="ArgumentException">The branch is blank.</exception>
    private static string Branch(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return value.StartsWith("refs/heads/", StringComparison.Ordinal) ? value : $"refs/heads/{value.Trim()}";
    }

    /// <summary>Validates an action-specific record identifier.</summary>
    /// <param name="item">The selected item.</param>
    /// <param name="prefix">The expected record kind.</param>
    /// <returns>The numeric ID.</returns>
    /// <exception cref="InvalidOperationException">The item has a different kind.</exception>
    private static string ItemNumber(HubItem item, string prefix)
    {
        if (!item.Id.StartsWith(prefix, StringComparison.Ordinal) || !int.TryParse(item.Id.AsSpan(prefix.Length), CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            throw new InvalidOperationException($"Select a {prefix.TrimEnd(':')} record for this action.");
        }

        return number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Checks that an action belongs to its section.</summary>
    /// <param name="section">The selected section.</param>
    /// <param name="action">The chosen action.</param>
    /// <returns>Whether the action is supported.</returns>
    private static bool Supports(string section, HubAction action)
    {
        foreach (var candidate in Actions(section))
        {
            if (candidate == action)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The validated mutation state.</summary>
    /// <param name="Repository">The repository.</param>
    /// <param name="Action">The action.</param>
    /// <param name="Item">The selected item.</param>
    /// <param name="Inputs">The input values.</param>
    /// <param name="Client">The authenticated client.</param>
    /// <param name="Token">Cancellation.</param>
    internal sealed record Mutation(HostedRepository Repository, HubAction Action, HubItem? Item, HubInputs Inputs, HttpClient Client, CancellationToken Token);

    /// <summary>A native API request.</summary>
    /// <param name="Method">The HTTP method.</param>
    /// <param name="Url">The API URL.</param>
    /// <param name="Body">The JSON body.</param>
    /// <param name="ContentType">The media type.</param>
    internal sealed record Request(HttpMethod Method, string Url, JsonNode? Body, string ContentType);
}
