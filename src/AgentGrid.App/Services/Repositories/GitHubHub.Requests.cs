// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Builds GitHub API commands for review and testing.</summary>
internal static partial class GitHubHub
{
    /// <summary>Builds an Actions command for the expected resource kind.</summary>
    /// <param name="path">The repository path.</param>
    /// <param name="action">The command name.</param>
    /// <param name="item">The selected resource.</param>
    /// <param name="values">The entered values.</param>
    /// <returns>The API command.</returns>
    private static (string Endpoint, string Method, JsonObject? Body) WorkflowRequest(string path, string action, HubItem? item, HubInputs values)
    {
        var workflow = action is DispatchAction or EnableWorkflowAction or DisableWorkflowAction;
        var id = TypedId(item, workflow ? "workflow:" : "run:");
        var suffix = action switch
        {
            DispatchAction => "dispatches",
            EnableWorkflowAction => "enable",
            DisableWorkflowAction => "disable",
            "Rerun" => "rerun",
            _ => "cancel",
        };
        var resource = workflow ? "workflows" : "runs";
        var method = action is EnableWorkflowAction or DisableWorkflowAction ? PutMethod : PostMethod;
        return ($"{path}/actions/{resource}/{id}/{suffix}", method, action == DispatchAction ? DispatchBody(values) : null);
    }

    /// <summary>Builds workflow dispatch inputs.</summary>
    /// <param name="values">The branch and optional JSON inputs.</param>
    /// <returns>The dispatch body.</returns>
    /// <exception cref="ArgumentException">Inputs are not a JSON object.</exception>
    private static JsonObject DispatchBody(HubInputs values)
    {
        var body = new JsonObject { ["ref"] = Required(values.First, "Branch") };
        if (!string.IsNullOrWhiteSpace(values.Second))
        {
            body["inputs"] = JsonNode.Parse(values.Second) as JsonObject
                ?? throw new ArgumentException("Workflow inputs must be a JSON object.", nameof(values));
        }

        return body;
    }

    /// <summary>Builds issue and pull request commands.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="section">The selected kind.</param>
    /// <param name="action">The command.</param>
    /// <param name="item">The selected item.</param>
    /// <param name="values">The entered values.</param>
    /// <returns>The API command.</returns>
    /// <exception cref="InvalidOperationException">An invalid item is selected.</exception>
    private static (string Endpoint, string Method, JsonObject? Body) IssueRequest(
        HostedRepository repository,
        string section,
        string action,
        HubItem? item,
        HubInputs values)
    {
        var path = RepositoryPath(repository);
        if (item is not null && !long.TryParse(item.Id, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            throw new InvalidOperationException("Select an issue or pull request.");
        }

        var id = item?.Id ?? string.Empty;
        return action switch
        {
            "Create issue" => ($"{path}/issues", PostMethod, new() { [TitleField] = Required(values.First, TitleLabel), [BodyField] = values.Second }),
            "Edit issue" => ($"{path}{IssuePath}{id}", PatchMethod, new() { [TitleField] = Required(values.First, TitleLabel), [BodyField] = values.Second }),
            "Create pull request" => ($"{path}/pulls", PostMethod, PullBody(values)),
            CommentAction => ($"{path}{IssuePath}{id}/comments", PostMethod, new() { [BodyField] = Required(values.First, CommentAction) }),
            "Assign Copilot" => ($"{path}{IssuePath}{id}/assignees", PostMethod, CopilotBody(repository, values)),
            "Approve" or "Request changes" => ($"{path}{PullPath}{id}/reviews", PostMethod, ReviewBody(action, item, values)),
            "Merge" or "Squash merge" => ($"{path}{PullPath}{id}/merge", PutMethod, MergeBody(action, item)),
            _ => ($"{path}{(section == IssuesSection ? IssuePath : PullPath)}{id}", PatchMethod,
                new() { [StateField] = action == CloseAction ? "closed" : "open" }),
        };
    }

    /// <summary>Builds a new pull request.</summary>
    /// <param name="values">The title and branches.</param>
    /// <returns>The request body.</returns>
    private static JsonObject PullBody(HubInputs values) => new()
    {
        [TitleField] = Required(values.First, TitleLabel),
        ["head"] = Required(values.Second, "Head branch"),
        ["base"] = Required(values.Third, BaseBranchLabel),
    };

    /// <summary>Builds Copilot issue assignment while preserving existing assignees.</summary>
    /// <param name="repository">The target repository.</param>
    /// <param name="values">The base branch and instructions.</param>
    /// <returns>The assignment body.</returns>
    private static JsonObject CopilotBody(HostedRepository repository, HubInputs values) => new()
    {
        ["assignees"] = new JsonArray(JsonValue.Create("copilot-swe-agent[bot]")),
        ["agent_assignment"] = new JsonObject
        {
            ["target_repo"] = $"{repository.Organization}/{repository.Name}",
            ["base_branch"] = Required(values.First, BaseBranchLabel),
            ["custom_instructions"] = values.Second,
        },
    };

    /// <summary>Builds a review pinned to the displayed revision.</summary>
    /// <param name="action">The review kind.</param>
    /// <param name="item">The pull request.</param>
    /// <param name="values">The review comment.</param>
    /// <returns>The review body.</returns>
    private static JsonObject ReviewBody(string action, HubItem? item, HubInputs values) => new()
    {
        [BodyField] = action == "Request changes" ? Required(values.First, "Review comment") : values.First,
        ["event"] = action == "Approve" ? "APPROVE" : "REQUEST_CHANGES",
        ["commit_id"] = Required(item?.Revision ?? string.Empty, "Current pull request revision"),
    };

    /// <summary>Builds a merge pinned to the displayed revision.</summary>
    /// <param name="action">The merge strategy.</param>
    /// <param name="item">The pull request.</param>
    /// <returns>The merge body.</returns>
    private static JsonObject MergeBody(string action, HubItem? item) => new()
    {
        ["merge_method"] = action == "Merge" ? "merge" : "squash",
        ["sha"] = Required(item?.Revision ?? string.Empty, "Current pull request revision"),
    };
}
